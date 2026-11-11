using ANDtr.Web.Models;
using Microsoft.EntityFrameworkCore;

namespace ANDtr.Web.Data;

// Finds the notices that match a keyword and the optional filters.
public class NoticeSearchService(ApplicationDbContext db)
{
    public async Task<List<Notice>> SearchAsync(NoticeSearchCriteria criteria)
    {
        var query = db.Notices.AsNoTracking();

        // keyword: matches any of the main text columns
        // (LIKE ignores upper and lower case in SQLite, Contains does not)
        if (!string.IsNullOrWhiteSpace(criteria.Keyword))
        {
            var pattern = $"%{criteria.Keyword.Trim()}%";
            query = query.Where(n =>
                EF.Functions.Like(n.ManufacturerRecallReason, pattern)
                || EF.Functions.Like(n.ProductDescription, pattern)
                || EF.Functions.Like(n.ProductCodeName, pattern)
                || EF.Functions.Like(n.FirmName, pattern)
                || EF.Functions.Like(n.RecallNumber, pattern)
                || (n.TradeName != null && EF.Functions.Like(n.TradeName, pattern)));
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

        // newest first by default
        return await query
            .OrderByDescending(n => n.CenterClassificationDate)
            .ToListAsync();
    }
}
