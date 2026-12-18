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
    public async Task Openverse_parses_results_filters_mature_and_skips_animated_filter()
    {
        var handler = new StubHandler((_, _) => JsonResponse("""
        {
          "results": [
            {
              "id": "ov-1",
              "title": "Iceland Peaks",
              "url": "http://cdn.example/peaks.jpg",
              "thumbnail": "https://cdn.example/peaks-thumb.jpg",
              "creator": "Alice",
              "license": "by-sa",
              "license_version": "4.0",
              "license_url": "https://creativecommons.org/licenses/by-sa/4.0/",
              "foreign_landing_url": "https://source.example/ov-1",
              "width": 1920,
              "height": 1080,
              "mature": false
            },
            {
              "id": "ov-mature",
              "title": "Skip Me",
              "url": "https://cdn.example/mature.jpg",
              "mature": true
            }
          ]
        }
        """));

        using var http = new HttpClient(handler);
        var provider = new OpenverseProvider(http);

        var animOnly = await provider.SearchAsync(new ContentSearchQuery("peaks", ContentMediaFilter.Animated), TestContext.Current.CancellationToken);
        Assert.Empty(animOnly.Items);
        Assert.Empty(handler.Requests);

        var result = await provider.SearchAsync(new ContentSearchQuery("peaks", ContentMediaFilter.All), TestContext.Current.CancellationToken);
        Assert.Null(result.Warning);
        var item = Assert.Single(result.Items);
        Assert.Equal("ov-1", item.Id);
        Assert.Equal("https://cdn.example/peaks.jpg", item.DownloadUrl);
        Assert.Equal("CC-BY-SA-4.0", item.License);
        Assert.Equal("Alice", item.Author);
        Assert.Equal((1920, 1080), (item.Width, item.Height));
    }

    [Fact]
    public async Task Nasa_parses_video_and_resolves_best_https_mp4_from_manifest()
    {
        var handler = new StubHandler((req, _) =>
        {
            if (req.RequestUri!.AbsolutePath.EndsWith("collection.json", StringComparison.Ordinal))
            {
                return JsonResponse("""
                [
                  "http://images-assets.nasa.gov/video/neb-1/neb-1~mobile.mp4",
                  "http://images-assets.nasa.gov/video/neb-1/neb-1~orig.mp4",
                  "http://images-assets.nasa.gov/video/neb-1/neb-1~large.mp4",
                  "http://images-assets.nasa.gov/video/neb-1/neb-1~thumb.jpg"
                ]
                """);
            }

            return JsonResponse("""
            {
              "collection": {
                "items": [
                  {
                    "href": "http://images-assets.nasa.gov/video/neb-1/collection.json",
                    "data": [{ "nasa_id": "neb-1", "title": "Trifid Nebula", "media_type": "video", "center": "JPL" }],
                    "links": [{ "href": "http://images-assets.nasa.gov/video/neb-1/neb-1~thumb.jpg", "rel": "preview", "render": "image" }]
                  }
                ]
              }
            }
            """);
        });

        using var http = new HttpClient(handler);
        var provider = new NasaMediaProvider(http);

        var result = await provider.SearchAsync(new ContentSearchQuery("nebula", ContentMediaFilter.Animated), TestContext.Current.CancellationToken);
        var item = Assert.Single(result.Items);
        Assert.Equal(WallpaperKind.Video, item.Kind);
        Assert.True(item.IsAnimated);
        Assert.Equal("Public-Domain", item.License);

        var resolvedUrl = await provider.ResolveDownloadUrlAsync(item, TestContext.Current.CancellationToken);
        Assert.Equal("https://images-assets.nasa.gov/video/neb-1/neb-1~large.mp4", resolvedUrl);
    }

    [Fact]
    public async Task Wikimedia_handles_busy_error_and_strips_html_from_author()
    {
        var busyHandler = new StubHandler((_, _) => JsonResponse("""
        { "error": { "code": "cirrussearch-too-busy-error", "info": "Search is currently too busy." } }
        """));
        using (var http = new HttpClient(busyHandler))
        {
            var provider = new WikimediaCommonsProvider(http);
            var res = await provider.SearchAsync(new ContentSearchQuery("aurora"), TestContext.Current.CancellationToken);
            Assert.Empty(res.Items);
            Assert.NotNull(res.Warning);
            Assert.Contains("busy", res.Warning, StringComparison.OrdinalIgnoreCase);
        }

        var okHandler = new StubHandler((_, _) => JsonResponse("""
        {
          "query": {
            "pages": {
              "101": {
                "title": "File:Aurora_Timelapsed.webm",
                "imageinfo": [{
                  "url": "https://upload.wikimedia.org/aurora.webm",
                  "thumburl": "https://upload.wikimedia.org/aurora-thumb.jpg",
                  "descriptionurl": "https://commons.wikimedia.org/wiki/File:Aurora_Timelapsed.webm",
                  "width": 1920,
                  "height": 1080,
                  "mime": "video/webm",
                  "extmetadata": {
                    "Artist": { "value": "<a href=\"https://example\">Bob &amp; Co</a>" },
                    "LicenseShortName": { "value": "CC BY 4.0" },
                    "LicenseUrl": { "value": "https://creativecommons.org/licenses/by/4.0" }
                  }
                }]
              }
            }
          }
        }
        """));
        using (var http = new HttpClient(okHandler))
        {
            var provider = new WikimediaCommonsProvider(http);
            var res = await provider.SearchAsync(new ContentSearchQuery("aurora", ContentMediaFilter.Animated), TestContext.Current.CancellationToken);
            var item = Assert.Single(res.Items);
            Assert.Equal(WallpaperKind.Video, item.Kind);
            Assert.Equal("Bob & Co", item.Author);
            Assert.Equal("CC BY 4.0", item.License);
            Assert.Equal(".webm", item.FileExtension);
        }
    }

    [Fact]
    public async Task Aggregator_isolates_provider_failures()
    {
        var okHandler = new StubHandler((_, _) => JsonResponse("""
        { "results": [{ "id": "ok-1", "title": "Good", "url": "https://cdn.example/good.jpg", "license": "cc0" }] }
        """));
        var failHandler = new StubHandler((_, _) => JsonResponse("oops", HttpStatusCode.InternalServerError));

        using var okHttp = new HttpClient(okHandler);
        using var failHttp = new HttpClient(failHandler);
        var aggregator = new ContentAggregator([new OpenverseProvider(okHttp), new NasaMediaProvider(failHttp)]);

        var (items, warnings) = await aggregator.SearchAsync(new ContentSearchQuery("sky"), ct: TestContext.Current.CancellationToken);
        Assert.Single(items);
        Assert.Single(warnings);
    }

    [Fact]
    public async Task Downloader_retries_resumes_with_range_saves_attribution_and_deduplicates()
    {
        var fullBytes = Encoding.UTF8.GetBytes("0123456789ABCDEF-wallpaper-bytes");
        var firstItem = new RemoteWallpaper(
            "id1", "openverse", "Night Sky", WallpaperKind.Image, false,
            "https://cdn.example/sky.png", null, "https://page.example/1",
            1920, 1080, "Jane", "CC0", "https://creativecommons.org/publicdomain/zero/1.0/", ".png");

        // Pre-seed partial file to test HTTP Range resume.
        var baseName = WallpaperDownloader.SanitizeFileName("openverse-id1-Night Sky");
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
