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
        
        // E2: Sort results by date (newest first)
        if (criteria.SortBy == "date")
        {
            return await query
                .OrderByDescending(n => n.CenterClassificationDate)
                .ToListAsync();
        }

        // E2: Sort results by severity (Class 1 first)
        if (criteria.SortBy == "severity")
        {
            return await query
                .OrderBy(n => n.RecallClass)
                .ThenByDescending(n => n.CenterClassificationDate)
                .ToListAsync();
        }

        // no keyword: show the newest notices first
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

    // E2: Suggest a similar keyword from the notice dataset
    public async Task<string?> SuggestKeywordAsync(string? keyword)
    {
        if (string.IsNullOrWhiteSpace(keyword))
            return null;

        keyword = keyword.Trim().ToLowerInvariant();

        if (keyword.Length < 3 || keyword.Length > 64)
            return null;

        var notices = await db.Notices
            .AsNoTracking()
            .Select(n => new
            {
                n.ProductCodeName,
                n.ProductDescription,
                n.ManufacturerRecallReason,
                n.FirmName,
                n.TradeName
            })
            .ToListAsync();

        var words = notices
            .SelectMany(n =>
                System.Text.RegularExpressions.Regex
                    .Matches(
                        $"{n.ProductCodeName} {n.ProductDescription} " +
                        $"{n.ManufacturerRecallReason} {n.FirmName} {n.TradeName}",
                        @"[a-zA-Z]{3,64}")
                    .Select(m => m.Value.ToLowerInvariant()))
            .Distinct()
            .ToList();

        var maxDistance = keyword.Length <= 4 ? 1 : 2;

        return words
            .Where(w => w != keyword)
            .Where(w => Math.Abs(w.Length - keyword.Length) <= maxDistance)
            .Select(w => new
            {
                Word = w,
                Distance = EditDistance(keyword, w)
            })
            .Where(x => x.Distance <= maxDistance)
            .OrderBy(x => x.Distance)
            .ThenBy(x => x.Word)
            .Select(x => x.Word)
            .FirstOrDefault();
    }

    private static int EditDistance(string a, string b)
    {
        var matrix = new int[a.Length + 1, b.Length + 1];

        for (int i = 0; i <= a.Length; i++)
            matrix[i, 0] = i;

        for (int j = 0; j <= b.Length; j++)
            matrix[0, j] = j;

        for (int i = 1; i <= a.Length; i++)
        {
            for (int j = 1; j <= b.Length; j++)
            {
                int cost = a[i - 1] == b[j - 1] ? 0 : 1;

                matrix[i, j] = Math.Min(
                    Math.Min(
                        matrix[i - 1, j] + 1,
                        matrix[i, j - 1] + 1),
                    matrix[i - 1, j - 1] + cost);
            }
        }

        return matrix[a.Length, b.Length];
    }

}
