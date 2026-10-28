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
        if (!string.IsNullOrWhiteSpace(criteria.Keyword))
        {
            var keyword = criteria.Keyword.Trim();
            query = query.Where(n =>
                n.ManufacturerRecallReason.Contains(keyword)
                || n.ProductDescription.Contains(keyword)
                || n.ProductCodeName.Contains(keyword)
                || n.FirmName.Contains(keyword)
                || n.RecallNumber.Contains(keyword)
                || (n.TradeName != null && n.TradeName.Contains(keyword)));
        }

        // product filter: the device category name
        if (!string.IsNullOrWhiteSpace(criteria.Product))
        {
            var product = criteria.Product.Trim();
            query = query.Where(n => n.ProductCodeName.Contains(product));
        }

        // model filter: the dataset has no model column, so model numbers live in the description
        if (!string.IsNullOrWhiteSpace(criteria.Model))
        {
            var model = criteria.Model.Trim();
            query = query.Where(n => n.ProductDescription.Contains(model));
        }

        // manufacturer filter
        if (!string.IsNullOrWhiteSpace(criteria.Manufacturer))
        {
            var manufacturer = criteria.Manufacturer.Trim();
            query = query.Where(n => n.FirmName.Contains(manufacturer));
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
