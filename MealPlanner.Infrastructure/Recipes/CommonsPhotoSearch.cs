using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using MealPlanner.Application;
using MealPlanner.Infrastructure.Planning;

namespace MealPlanner.Infrastructure.Recipes;

public sealed class CommonsPhotoSearch(HttpClient http)
{
    private const string SearchUrl = "https://commons.wikimedia.org/w/api.php?action=query&format=json&formatversion=2" +
        "&generator=search&gsrnamespace=6&gsrlimit=15&prop=imageinfo&iiprop=url%7Csize%7Cmime%7Cextmetadata&iiurlwidth=2560" +
        "&iiextmetadatalanguage=en&iiextmetadatafilter=Artist%7CAttribution%7CLicenseShortName%7CLicenseUrl%7CImageDescription&gsrsearch=";

    private sealed record SearchResponse(SearchResult? Query, JsonElement? Error);
    private sealed record SearchResult(Page[]? Pages);
    private sealed record Page(int PageId, string Title, ImageInfo[]? ImageInfo);
    private sealed record ImageInfo(string? Url, string? ThumbUrl, string? DescriptionUrl, int Width, int Height,
        long Size, string? Mime, Dictionary<string, Metadata>? ExtMetadata);
    private sealed record Metadata(string? Value);
    private sealed record Candidate(PhotoCandidate Match, RecipeCredit Credit, Uri[] Downloads);

    public async Task<PreparedPhoto?> FindAsync(RecipeInput dish, AiKitchen ai, PhotoExclusions excluded, CancellationToken ct)
    {
        var queries = await ai.PhotoQueriesAsync(dish, ct);
        var seen = new HashSet<int>();
        foreach (var query in queries)
        {
            SearchResponse? result;
            try { result = await http.GetFromJsonAsync<SearchResponse>(SearchUrl + Uri.EscapeDataString(query), ct); }
            catch (Exception ex) when (ex is HttpRequestException or JsonException || ex is OperationCanceledException && !ct.IsCancellationRequested)
            { throw Unavailable(); }
            if (result is null || result.Error.HasValue) throw Unavailable();
            var candidates = (result.Query?.Pages ?? []).Where(p => seen.Add(p.PageId)).Select(Parse).OfType<Candidate>()
                .Where(c => !excluded.ContainsSource(c.Credit.Url)).ToDictionary(c => c.Match.Id);
            if (candidates.Count == 0) continue;
            var matches = await ai.MatchDishPhotosAsync(dish, candidates.Values.Select(c => c.Match).ToArray(), ct);
            foreach (var id in matches)
            {
                var candidate = candidates[id];
                foreach (var url in candidate.Downloads)
                {
                    try
                    {
                        using var response = await http.GetAsync(url, ct);
                        if (!response.IsSuccessStatusCode) continue;
                        using var stream = await response.Content.ReadAsStreamAsync(ct);
                        var photo = await RecipeImageService.PrepareAsync(stream, 240, ct);
                        if (excluded.ContainsPhoto(photo.Thumbnail)) break;
                        return new(photo.Full, photo.Thumbnail, null, candidate.Credit);
                    }
                    catch (Exception ex) when (ex is HttpRequestException or PlannerException { Status: 400 or 413 or 415 or 422 } ||
                        ex is OperationCanceledException && !ct.IsCancellationRequested) { }
                }
            }
        }
        return null;
    }

    private static Candidate? Parse(Page page)
    {
        var info = page.ImageInfo?.FirstOrDefault();
        if (info?.Mime is not ("image/jpeg" or "image/png" or "image/webp") || Math.Min(info.Width, info.Height) < 240 ||
            !Trusted(info.DescriptionUrl, "commons.wikimedia.org", "/wiki/File:", out var source)) return null;
        string Field(string key) => PlainText(info.ExtMetadata?.GetValueOrDefault(key)?.Value);
        var license = Field("LicenseShortName");
        var licenseUrl = Field("LicenseUrl").Replace("http://creativecommons.org/", "https://creativecommons.org/", StringComparison.Ordinal);
        if (license == "Public domain" && licenseUrl.Length == 0) licenseUrl = "https://creativecommons.org/publicdomain/mark/1.0/";
        if (!Trusted(licenseUrl, "creativecommons.org", "/", out var terms) ||
            !Regex.IsMatch(terms.AbsolutePath, @"^/(?:licenses/(?:by|by-sa)|publicdomain/(?:zero|mark))/\d+\.\d+(?:/|$)")) return null;
        var artist = Field("Attribution");
        if (artist.Length == 0) artist = Field("Artist");
        if (artist.Length == 0 || license.Length == 0) return null;
        var downloads = new List<Uri>();
        if (info.Size is > 0 and <= RecipeImageService.MaxBytes && (long)info.Width * info.Height <= 16000000 &&
            Trusted(info.Url, "upload.wikimedia.org", "/wikipedia/commons/", out var original)) downloads.Add(original);
        if ((Trusted(info.ThumbUrl, "thumb.wikimedia.org", "/wikipedia/commons/thumb/", out var thumb) ||
             Trusted(info.ThumbUrl, "upload.wikimedia.org", "/wikipedia/commons/thumb/", out thumb)) && !downloads.Contains(thumb)) downloads.Add(thumb);
        if (downloads.Count == 0) return null;
        var description = Field("ImageDescription");
        return new(new(page.PageId, page.Title, description[..Math.Min(700, description.Length)], info.Width, info.Height),
            new(artist + " · Wikimedia Commons", source.AbsoluteUri, license, terms.AbsoluteUri), downloads.ToArray());
    }

    private static string PlainText(string? value) => WebUtility.HtmlDecode(
        Regex.Replace(value ?? "", "<[^>]*>", "", RegexOptions.NonBacktracking)).Trim();

    private static bool Trusted(string? value, string host, string path, out Uri uri) =>
        Uri.TryCreate(value, UriKind.Absolute, out uri!) && uri.Scheme == "https" && uri.Host == host &&
        uri.IsDefaultPort && uri.UserInfo.Length == 0 && uri.AbsolutePath.StartsWith(path, StringComparison.Ordinal);

    private static PlannerException Unavailable() => new(503, "Wikimedia Commons kunne ikke gennemføre billedsøgningen. Prøv igen senere.");
}
