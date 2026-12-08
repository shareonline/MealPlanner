using System.Net;
using System.Text.Json;
using SkiaSharp;

namespace MealPlanner.Tests;

internal sealed class PhotoCatalogueFixture : HttpMessageHandler
{
    public Func<Uri, HttpResponseMessage?>? Intercept { get; set; }
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        var uri = request.RequestUri!;
        if (Intercept?.Invoke(uri) is {} response) return Task.FromResult(response);
        var slugs = new[] { "chicken", "pork", "beef", "fish", "lentil" }.SelectMany(group =>
            Enumerable.Range(1, 10).Select(n => $"{group}-stew-{n}"));
        HttpContent body;
        if (uri.AbsolutePath == "/sitemap.xml")
            body = new StringContent("<urlset xmlns='http://www.sitemaps.org/schemas/sitemap/0.9'>" +
                string.Concat(slugs.Select(s => $"<url><loc>https://foodhero.org/recipes/{s}</loc></url>")) + "</urlset>");
        else if (uri.AbsolutePath.StartsWith("/sites/") || uri.AbsolutePath.EndsWith(".webp"))
        {
            using var bitmap = uri.AbsolutePath.EndsWith("/tiny-photo.jpg") ? new SKBitmap(20, 20) : new SKBitmap(320, 240);
            bitmap.Erase(uri.AbsolutePath.EndsWith("/chicken-stew-2.jpg") || uri.AbsolutePath.EndsWith("/Alternate.webp") ? SKColors.Blue : SKColors.Green);
            using var image = bitmap.Encode(SKEncodedImageFormat.Jpeg, 80);
            body = new ByteArrayContent(image.ToArray());
        }
        else if (uri.Host == "www.makebetterfood.com")
        {
            if (uri.AbsolutePath == "/recipes/entrees/")
                body = new StringContent(string.Concat(slugs.Select(s => $"<h2><a href='/recipes/{s}/'>{s}</a></h2>")));
            else
            {
                var slug = uri.Segments.Last().TrimEnd('/');
                body = new StringContent($"""
                    <h1 itemprop="name">{slug}</h1>
                    <img src="/recipes/{slug}/{slug}.webp" itemprop="image"/>
                    <li class="ingredient font-bold"><span>200 g</span> beans</li>
                    <li class="ingredient font-bold">Salt &amp; pepper</li>
                    <li class="direction mb-5">Boil. Serve.</li>
                    """);
            }
        }
        else
        {
            var slug = uri.Segments.Last();
            var node = new Dictionary<string, object> { ["@type"]="Recipe", ["name"]=slug,
                ["recipeIngredient"]=new[]{"beans","onions"}, ["recipeInstructions"]="Boil. Serve.",
                ["image"]=new { url=$"https://foodhero.org/sites/foodhero-prod/files/recipe-imgs/{slug}.jpg" } };
            body = new StringContent("<script type='application/ld+json'>" +
                JsonSerializer.Serialize(new Dictionary<string,object> { ["@graph"]=new[]{node} }) + "</script>");
        }
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = body });
    }
}
