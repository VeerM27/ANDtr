using ANDtr.Web.Models;
using Microsoft.EntityFrameworkCore;

namespace ANDtr.Web.Data;

// Finds the notices that match a keyword and the optional filters.
public class NoticeSearchService(ApplicationDbContext db)
{
    public async Task<List<Notice>> SearchAsync(NoticeSearchCriteria criteria)
    {
        var query = db.Notices.AsNoTracking();

        // the keyword without spaces at the start or end ("" if nothing was typed)
        var keyword = criteria.Keyword?.Trim() ?? string.Empty;
        var keywordPattern = $"%{keyword}%";

        // keyword: matches any of the main text columns
        // (LIKE ignores upper and lower case in SQLite, Contains does not)
        if (keyword.Length > 0)
        {
            query = query.Where(n =>
                EF.Functions.Like(n.ManufacturerRecallReason, keywordPattern)
                || EF.Functions.Like(n.ProductDescription, keywordPattern)
                || EF.Functions.Like(n.ProductCodeName, keywordPattern)
                || EF.Functions.Like(n.FirmName, keywordPattern)
                || EF.Functions.Like(n.RecallNumber, keywordPattern)
                || (n.TradeName != null && EF.Functions.Like(n.TradeName, keywordPattern)));
        }

        // product filter: the device category name
        if (!string.IsNullOrWhiteSpace(criteria.Product))
        {
            var pattern = $"%{criteria.Product.Trim()}%";
            query = query.Where(n => EF.Functions.Like(n.ProductCodeName, pattern));
        }

        // model filter: the dataset has no model column, so model numbers live in the description
        if (!string.IsNullOrWhiteSpace(criteria.Model))
        {
            var pattern = $"%{criteria.Model.Trim()}%";
            query = query.Where(n => EF.Functions.Like(n.ProductDescription, pattern));
        }

        // manufacturer filter
        if (!string.IsNullOrWhiteSpace(criteria.Manufacturer))
        {
            var pattern = $"%{criteria.Manufacturer.Trim()}%";
            query = query.Where(n => EF.Functions.Like(n.FirmName, pattern));
        }

        // date range: uses the date the FDA classified the recall
        if (criteria.From is not null)
        {
            query = query.Where(n => n.CenterClassificationDate >= criteria.From);
        }

        if (criteria.To is not null)
        {
            query = query.Where(n => n.CenterClassificationDate <= criteria.To);
        }

        // no keyword: nothing to rank by, so show the newest notices first
        if (keyword.Length == 0)
        {
            return await query
                .OrderByDescending(n => n.CenterClassificationDate)
                .ToListAsync();
        }

        // keyword given: relevance ranking (acceptance criterion 2)
        // a notice gets 1 point for every field that contains the keyword,
        // the highest score comes first, and equal scores are shown newest first
        return await query
            .OrderByDescending(n =>
                (EF.Functions.Like(n.ManufacturerRecallReason, keywordPattern) ? 1 : 0)
                + (EF.Functions.Like(n.ProductDescription, keywordPattern) ? 1 : 0)
                + (EF.Functions.Like(n.ProductCodeName, keywordPattern) ? 1 : 0)
                + (EF.Functions.Like(n.FirmName, keywordPattern) ? 1 : 0)
                + (EF.Functions.Like(n.RecallNumber, keywordPattern) ? 1 : 0)
                + (n.TradeName != null && EF.Functions.Like(n.TradeName, keywordPattern) ? 1 : 0))
            .ThenByDescending(n => n.CenterClassificationDate)
            .ToListAsync();
    }
}
