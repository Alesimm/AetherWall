using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using AetherWall.Core;
using Xunit;

namespace AetherWall.Core.Tests;

public sealed class ContentProviderTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "aetherwall-m6-tests-" + Guid.NewGuid().ToString("N"));

    public ContentProviderTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_dir))
            {
                Directory.Delete(_dir, recursive: true);
            }
        }
        catch (IOException)
        {
        }
    }

    private sealed class StubHandler(Func<HttpRequestMessage, int, HttpResponseMessage> responder) : HttpMessageHandler
    {
        private int _calls;

        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            var call = Interlocked.Increment(ref _calls);
            return Task.FromResult(responder(request, call));
        }
    }

    private static HttpResponseMessage JsonResponse(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    [Fact]
    public async Task Aggregator_isolates_provider_failures()
    {
        var okHandler = new StubHandler((_, _) => JsonResponse("""
        { "data": [{ "id": "ok-1", "category": "general", "purity": "sfw", "path": "https://w.wallhaven.cc/full/ok.jpg" }] }
        """));
        var failHandler = new StubHandler((_, _) => JsonResponse("oops", HttpStatusCode.InternalServerError));

        using var okHttp = new HttpClient(okHandler);
        using var failHttp = new HttpClient(failHandler);
        var broken = new WorkshopCatalogProvider(failHttp, "https://example.invalid/w.json", Path.Combine(_dir, "no-existe.json"));
        var aggregator = new ContentAggregator([new WallhavenProvider(okHttp), broken]);

        var (items, warnings) = await aggregator.SearchAsync(new ContentSearchQuery("sky"), ct: TestContext.Current.CancellationToken);
        Assert.Single(items);
        Assert.Single(warnings);
    }

    [Fact]
    public async Task A_timeout_is_reported_and_does_not_silence_the_search()
    {
        // Lo que lanza HttpClient cuando se agota su tiempo de espera.
        var slow = new StubHandler((_, _) => throw new TaskCanceledException("timeout"));
        using var http = new HttpClient(slow);
        var localFile = Path.Combine(_dir, "local.json");
        await File.WriteAllTextAsync(localFile, """{ "schema": 1, "items": [ { "id": "a", "title": "Local", "author": "x", "category": "c", "kind": "Image", "isAnimated": false, "downloadUrl": "https://example.com/a.jpg", "license": "CC0", "fileExtension": ".jpg" } ] }""", TestContext.Current.CancellationToken);
        var aggregator = new ContentAggregator([new WorkshopCatalogProvider(http, "https://example.invalid/w.json", localFile), new WallhavenProvider(http)]);

        var (items, warnings) = await aggregator.SearchAsync(new ContentSearchQuery("popular"), ct: TestContext.Current.CancellationToken);

        Assert.Equal("Local", Assert.Single(items).Title);
        Assert.Equal(2, warnings.Count);

        var (secondPage, _) = await aggregator.SearchAsync(new ContentSearchQuery("popular", Page: 2), "workshop", TestContext.Current.CancellationToken);
        Assert.Empty(secondPage);
    }

    [Fact]
    public async Task Downloader_retries_resumes_with_range_saves_attribution_and_deduplicates()
    {
        var fullBytes = Encoding.UTF8.GetBytes("0123456789ABCDEF-wallpaper-bytes");
        var firstItem = new RemoteWallpaper(
            "id1", "wallhaven", "Night Sky", WallpaperKind.Image, false,
            "https://cdn.example/sky.png", null, "https://page.example/1",
            1920, 1080, "Jane", "CC0", "https://creativecommons.org/publicdomain/zero/1.0/", ".png");

        // Pre-seed partial file to test HTTP Range resume.
        var baseName = WallpaperDownloader.SanitizeFileName("wallhaven-id1-Night Sky");
        var partPath = Path.Combine(_dir, baseName + ".png.part");
        await File.WriteAllBytesAsync(partPath, fullBytes[..10], TestContext.Current.CancellationToken);

        RangeHeaderValue? seenRange = null;
        var handler = new StubHandler((req, call) =>
        {
            // First attempt returns transient 503; second succeeds with 206 Partial Content.
            if (call == 1)
            {
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            }

            seenRange = req.Headers.Range;
            var resp = new HttpResponseMessage(HttpStatusCode.PartialContent)
            {
                Content = new ByteArrayContent(fullBytes[10..]),
            };
            resp.Content.Headers.ContentRange = new ContentRangeHeaderValue(10, fullBytes.Length - 1, fullBytes.Length);
            return resp;
        });

        var reported = new List<int>();
        var progress = new Progress<DownloadProgress>(p =>
        {
            if (p.Percent is { } pct)
            {
                reported.Add(pct);
            }
        });

        using var http = new HttpClient(handler);
        var downloader = new WallpaperDownloader(http, _dir);
        var result = await downloader.DownloadAsync(firstItem, progress: progress, ct: TestContext.Current.CancellationToken);

        Assert.False(result.Deduplicated);
        Assert.NotNull(seenRange);
        Assert.Equal(10, seenRange.Ranges.First().From);
        Assert.Equal(fullBytes, await File.ReadAllBytesAsync(result.FilePath, TestContext.Current.CancellationToken));
        Assert.True(File.Exists(result.AttributionPath));
        Assert.Contains(reported, pct => pct > 0);

        var attrJson = await File.ReadAllTextAsync(result.AttributionPath, TestContext.Current.CancellationToken);
        var attr = JsonSerializer.Deserialize(attrJson, CoreJsonContext.Default.WallpaperAttribution);
        Assert.NotNull(attr);
        Assert.Equal("Jane", attr.Author);
        Assert.Equal("CC0", attr.License);
        Assert.Equal(result.Sha256, attr.Sha256);

        // Downloading identical bytes under a different remote id must deduplicate cleanly.
        var dupItem = firstItem with { Id = "id2", Title = "Same Sky Copy" };
        var dupHandler = new StubHandler((_, _) => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(fullBytes),
        });
        using var dupHttp = new HttpClient(dupHandler);
        var dupDownloader = new WallpaperDownloader(dupHttp, _dir);
        var dupResult = await dupDownloader.DownloadAsync(dupItem, ct: TestContext.Current.CancellationToken);

        Assert.True(dupResult.Deduplicated);
        Assert.Equal(result.FilePath, dupResult.FilePath);

        // Descubrir usa esto para mostrar «Aplicar» en lo que ya está en disco.
        Assert.Equal(result.FilePath, downloader.FindDownloaded(firstItem));
        Assert.Null(downloader.FindDownloaded(firstItem with { Id = "nunca-descargado" }));
    }

    [Fact]
    public void Sanitize_filename_removes_traversal_and_invalid_chars()
    {
        var clean = WallpaperDownloader.SanitizeFileName(@"..\..\bad:name/with*chars?.mp4");
        Assert.DoesNotContain("..", clean);
        Assert.DoesNotContain('\\', clean);
        Assert.DoesNotContain('/', clean);
        Assert.DoesNotContain(':', clean);
        Assert.DoesNotContain('*', clean);
        Assert.DoesNotContain('?', clean);
    }

    [Fact]
    public async Task Wallhaven_maps_categories_filters_sfw_and_skips_animated_only()
    {
        Uri? capturedUri = null;
        var handler = new StubHandler((req, _) =>
        {
            capturedUri = req.RequestUri;
            return JsonResponse("""
            {
              "data": [
                {
                  "id": "wh-anime-1",
                  "url": "https://wallhaven.cc/w/wh-anime-1",
                  "purity": "sfw",
                  "category": "anime",
                  "dimension_x": 3840,
                  "dimension_y": 2160,
                  "file_type": "image/png",
                  "path": "https://w.wallhaven.cc/full/wh/wallhaven-wh-anime-1.png",
                  "thumbs": { "large": "https://th.wallhaven.cc/lg/wh/wh-anime-1.jpg" }
                },
                {
                  "id": "wh-skip",
                  "purity": "sketchy",
                  "category": "anime",
                  "path": "https://w.wallhaven.cc/full/wh/skip.jpg"
                }
              ]
            }
            """);
        });

        using var http = new HttpClient(handler);
        var provider = new WallhavenProvider(http);

        // Animated-only filter skips Wallhaven (stills only).
        var anim = await provider.SearchAsync(new ContentSearchQuery("anime", ContentMediaFilter.Animated), TestContext.Current.CancellationToken);
        Assert.Empty(anim.Items);
        Assert.Null(capturedUri);

        // Anime category queries categories=010, purity=100, widescreen >=1080p, toplist.
        var res = await provider.SearchAsync(new ContentSearchQuery("anime"), TestContext.Current.CancellationToken);
        Assert.NotNull(capturedUri);
        Assert.Contains("categories=010", capturedUri.Query);
        Assert.Contains("purity=100", capturedUri.Query);
        Assert.Contains("atleast=1920x1080", capturedUri.Query);
        Assert.Contains("sorting=toplist", capturedUri.Query);

        var item = Assert.Single(res.Items);
        Assert.Equal("wh-anime-1", item.Id);
        Assert.Equal(".png", item.FileExtension);
        Assert.Equal((3840, 2160), (item.Width, item.Height));
        Assert.Equal("https://th.wallhaven.cc/lg/wh/wh-anime-1.jpg", item.ThumbnailUrl);
    }

    [Fact]
    public async Task Workshop_loads_remote_filters_tags_and_falls_back_to_local_file()
    {
        const string catalogJson = """
        {
          "schema": 1,
          "items": [
            {
              "id": "ws-vid-1",
              "title": "Earth Orbit Loop",
              "author": "NASA",
              "category": "space",
              "tags": ["earth", "animated", "popular"],
              "kind": "Video",
              "isAnimated": true,
              "downloadUrl": "http://example.com/earth loop.mp4",
              "thumbnailUrl": "https://example.com/earth.jpg",
              "width": 1920,
              "height": 1080,
              "license": "Public-Domain",
              "fileExtension": ".mp4"
            },
            {
              "id": "ws-img-1",
              "title": "Night Car",
              "author": "Creator",
              "category": "cars",
              "tags": ["car", "autos"],
              "kind": "Image",
              "isAnimated": false,
              "downloadUrl": "https://example.com/car.jpg",
              "width": 3840,
              "height": 2160,
              "license": "CC0-1.0",
              "fileExtension": ".jpg"
            }
          ]
        }
        """;

        var localFile = Path.Combine(_dir, "workshop.json");
        await File.WriteAllTextAsync(localFile, catalogJson, TestContext.Current.CancellationToken);

        // Remote failure -> falls back cleanly to local bundled catalog file.
        var offlineHandler = new StubHandler((_, _) => throw new HttpRequestException("offline"));
        using var http = new HttpClient(offlineHandler);
        var provider = new WorkshopCatalogProvider(http, "https://example.invalid/workshop.json", localFile);

        var animOnly = await provider.SearchAsync(new ContentSearchQuery("popular", ContentMediaFilter.Animated), TestContext.Current.CancellationToken);
        var vid = Assert.Single(animOnly.Items);
        Assert.Equal("ws-vid-1", vid.Id);
        Assert.Equal("https://example.com/earth%20loop.mp4", vid.DownloadUrl);
        Assert.NotNull(animOnly.Warning);

        var cars = await provider.SearchAsync(new ContentSearchQuery("autos"), TestContext.Current.CancellationToken);
        var car = Assert.Single(cars.Items);
        Assert.Equal("ws-img-1", car.Id);
    }

    [Fact]
    public void Wallhaven_maps_retro_paisajes_and_space_queries()
    {
        var (retroCat, retroQuery, retroSort) = WallhavenProvider.MapQuery("retro");
        Assert.Equal(("110", "retro synthwave", "toplist"), (retroCat, retroQuery, retroSort));

        var (landCat, landQuery, landSort) = WallhavenProvider.MapQuery("paisajes");
        Assert.Equal(("100", "landscape nature", "toplist"), (landCat, landQuery, landSort));

        var (spaceCat, spaceQuery, spaceSort) = WallhavenProvider.MapQuery("space");
        Assert.Equal(("100", "space galaxy", "toplist"), (spaceCat, spaceQuery, spaceSort));
    }
}
