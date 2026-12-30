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

    private static RemoteWallpaper Video(string id) => new(
        id, "workshop", "Clip", WallpaperKind.Video, true, "https://cdn.example/clip.mp4", null, null,
        1920, 1080, "Ana", "CC0", null, ".mp4");

    private string PartFor(RemoteWallpaper item) =>
        Path.Combine(_dir, WallpaperDownloader.SanitizeFileName($"{item.ProviderId}-{item.Id}-{item.Title}") + ".mp4.part");

    [Fact]
    public async Task A_partial_file_that_does_not_match_the_server_is_downloaded_again()
    {
        var ct = TestContext.Current.CancellationToken;
        var good = Encoding.UTF8.GetBytes("contenido-bueno");
        var item = Video("viejo");
        await File.WriteAllBytesAsync(PartFor(item), new byte[40], ct); // más largo que el archivo real
        using var http = new HttpClient(new StubHandler((req, _) =>
        {
            if (req.Headers.Range is null)
            {
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(good) };
            }

            var refused = new HttpResponseMessage(HttpStatusCode.RequestedRangeNotSatisfiable) { Content = new ByteArrayContent([]) };
            refused.Content.Headers.ContentRange = new ContentRangeHeaderValue(good.Length);
            return refused;
        }));

        var result = await new WallpaperDownloader(http, _dir).DownloadAsync(item, ct: ct);

        Assert.Equal(good, await File.ReadAllBytesAsync(result.FilePath, ct));
    }

    [Fact]
    public async Task A_partial_file_that_was_already_complete_is_kept()
    {
        var ct = TestContext.Current.CancellationToken;
        var good = Encoding.UTF8.GetBytes("contenido-completo");
        var item = Video("completo");
        await File.WriteAllBytesAsync(PartFor(item), good, ct);
        var handler = new StubHandler((_, _) =>
        {
            var refused = new HttpResponseMessage(HttpStatusCode.RequestedRangeNotSatisfiable) { Content = new ByteArrayContent([]) };
            refused.Content.Headers.ContentRange = new ContentRangeHeaderValue(good.Length);
            return refused;
        });
        using var http = new HttpClient(handler);

        var result = await new WallpaperDownloader(http, _dir).DownloadAsync(item, ct: ct);

        Assert.Equal(good, await File.ReadAllBytesAsync(result.FilePath, ct));
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task A_web_page_is_never_saved_as_a_wallpaper()
    {
        using var http = new HttpClient(new StubHandler((_, _) =>
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<html>Inicia sesión</html>", Encoding.UTF8, "text/html") }));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new WallpaperDownloader(http, _dir).DownloadAsync(Video("pagina"), ct: TestContext.Current.CancellationToken));
        Assert.Empty(Directory.GetFiles(_dir));
    }

    /// <summary>Un servidor que manda unos bytes y se queda callado sin cerrar la conexión.</summary>
    private sealed class SilentStream(byte[] first) : MemoryStream(first)
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var read = await base.ReadAsync(buffer, cancellationToken);
            if (read == 0)
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }

            return read;
        }
    }

    [Fact]
    public async Task A_stalled_download_is_resumed_instead_of_hanging()
    {
        var ct = TestContext.Current.CancellationToken;
        var all = Encoding.UTF8.GetBytes("primera-parte|segunda-parte");
        using var http = new HttpClient(new StubHandler((req, call) =>
        {
            if (call == 1)
            {
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new SilentStream(all[..14])) };
            }

            var from = (int)req.Headers.Range!.Ranges.First().From!.Value;
            var rest = new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = new ByteArrayContent(all[from..]) };
            rest.Content.Headers.ContentRange = new ContentRangeHeaderValue(from, all.Length - 1, all.Length);
            return rest;
        }));

        var result = await new WallpaperDownloader(http, _dir, TimeSpan.FromMilliseconds(200)).DownloadAsync(Video("lento"), ct: ct);

        Assert.Equal(all, await File.ReadAllBytesAsync(result.FilePath, ct));
    }

    [Fact]
    public async Task Cancelling_a_download_is_not_treated_as_a_server_failure()
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var handler = new StubHandler((_, _) => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new SilentStream([1, 2, 3])) });
        using var http = new HttpClient(handler);
        var download = new WallpaperDownloader(http, _dir).DownloadAsync(Video("cancelado"), ct: cts.Token);

        cts.CancelAfter(100);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => download);
        Assert.Single(handler.Requests);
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

    [Theory]
    [InlineData("MotionBGs", "Nissan GT-R", "https://motionbgs.com/search?q=Nissan%20GT-R")]
    [InlineData("DesktopHut", "autos", "https://www.desktophut.com/search/cars")]
    [InlineData("MoeWalls", "popular", "https://moewalls.com/")]
    [InlineData("MyLiveWallpapers", "anime", "https://mylivewallpapers.com/")]
    [InlineData("Pixabay", "a/../b?x=1&y", "https://pixabay.com/videos/search/a%2F..%2Fb%3Fx%3D1%26y/")]
    public void External_sites_open_the_search_with_the_typed_text(string site, string term, string expected) =>
        Assert.Equal(expected, ExternalSites.All.Single(s => s.Name == site).BuildUrl(term));

    [Fact]
    public void Every_external_site_is_https()
    {
        Assert.All(ExternalSites.All, s =>
        {
            Assert.StartsWith("https://", s.BuildUrl(null), StringComparison.Ordinal);
            Assert.StartsWith(new Uri(s.HomeUrl).GetLeftPart(UriPartial.Authority), s.BuildUrl("anime"), StringComparison.Ordinal);
        });
    }

    [Theory]
    [InlineData("autos", "night-drive")]
    [InlineData("anime", "sakura-breeze")]
    [InlineData("espacio", "nebula-drift")]
    [InlineData("juegos", "pixel-hills")]
    [InlineData("Neon Rain", "neon-rain")]
    public async Task Included_shaders_are_found_by_category_or_name(string term, string expected)
    {
        var provider = new BuiltInShaderProvider(ShadersFolder());
        var result = await provider.SearchAsync(new ContentSearchQuery(term), TestContext.Current.CancellationToken);

        Assert.Contains(result.Items, i => i.Id == expected && i.Kind == WallpaperKind.Shader && File.Exists(i.DownloadUrl));
        Assert.True(result.Items.Count < Directory.GetFiles(ShadersFolder()).Length);
    }

    [Fact]
    public async Task Included_shaders_all_have_name_and_tags_and_hide_from_images()
    {
        var provider = new BuiltInShaderProvider(ShadersFolder());
        var ct = TestContext.Current.CancellationToken;
        var all = await provider.SearchAsync(new ContentSearchQuery("popular"), ct);

        Assert.Equal(Directory.GetFiles(ShadersFolder(), "*.hlsl").Length, all.Items.Count);
        Assert.All(all.Items, i => Assert.True(char.IsUpper(i.Title[0]) && !i.Title.Contains('—'), i.Title));
        Assert.All(all.Items, i => Assert.Contains("// Etiquetas:", File.ReadAllText(i.DownloadUrl), StringComparison.Ordinal));
        Assert.Empty((await provider.SearchAsync(new ContentSearchQuery("popular", ContentMediaFilter.Images), ct)).Items);
        Assert.Empty((await provider.SearchAsync(new ContentSearchQuery("popular", Page: 2), ct)).Items);
    }

    private static string ShadersFolder([System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "catalog", "shaders"));

    private const string PixabayJson = """
        {"total":2,"totalHits":2,"hits":[
          {"id":125,"pageURL":"https://pixabay.com/videos/id-125/","type":"film","tags":"car, night, road, city","user":"Ana",
           "videos":{
             "large":{"url":"https://cdn.pixabay.com/video/125_large.mp4","width":3840,"height":2160,"size":9,"thumbnail":"https://cdn.pixabay.com/video/125_large.jpg"},
             "medium":{"url":"https://cdn.pixabay.com/video/125_medium.mp4","width":1920,"height":1080,"size":5,"thumbnail":"https://cdn.pixabay.com/video/125_medium.jpg"}}},
          {"id":126,"tags":"","videos":{"large":{"url":"","width":0,"height":0,"size":0,"thumbnail":""}}}
        ]}
        """;

    [Fact]
    public async Task Pixabay_picks_a_reasonable_size_and_caches_for_a_day_without_storing_the_key()
    {
        var calls = new List<string>();
        using var http = new HttpClient(new StubHandler((req, _) =>
        {
            calls.Add(req.RequestUri!.AbsoluteUri);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(PixabayJson) };
        }));
        var cache = Path.Combine(_dir, "cache");
        var provider = new PixabayProvider(http, () => " clave-secreta ", cache);
        var ct = TestContext.Current.CancellationToken;

        var item = Assert.Single((await provider.SearchAsync(new ContentSearchQuery("autos"), ct)).Items);
        Assert.Equal("https://cdn.pixabay.com/video/125_medium.mp4", item.DownloadUrl);
        Assert.Equal((1920, 1080, "Ana", "Car · night · road"), (item.Width, item.Height, item.Author, item.Title));
        Assert.Contains("key=clave-secreta&", calls[0], StringComparison.Ordinal);
        Assert.Contains("q=cars&lang=en", calls[0], StringComparison.Ordinal);
        Assert.Contains("safesearch=true", calls[0], StringComparison.Ordinal);

        Assert.Single((await provider.SearchAsync(new ContentSearchQuery("autos"), ct)).Items);
        Assert.Single(calls);
        var file = Assert.Single(Directory.GetFiles(cache));
        Assert.DoesNotContain("clave-secreta", file + await File.ReadAllTextAsync(file, ct), StringComparison.Ordinal);

        File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddHours(-25));
        await provider.SearchAsync(new ContentSearchQuery("autos"), ct);
        Assert.Equal(2, calls.Count);
    }

    [Fact]
    public async Task A_damaged_pixabay_cache_is_requested_again()
    {
        var calls = 0;
        using var http = new HttpClient(new StubHandler((_, _) =>
        {
            calls++;
            return JsonResponse(PixabayJson);
        }));
        var cache = Path.Combine(_dir, "cache-rota");
        var provider = new PixabayProvider(http, () => "clave", cache);
        var ct = TestContext.Current.CancellationToken;
        await provider.SearchAsync(new ContentSearchQuery("autos"), ct);
        await File.WriteAllTextAsync(Assert.Single(Directory.GetFiles(cache)), "{ \"hits\": [", ct); // escritura a medias

        var result = await provider.SearchAsync(new ContentSearchQuery("autos"), ct);

        Assert.Null(result.Warning);
        Assert.Single(result.Items);
        Assert.Equal(2, calls);
    }

    [Theory]
    [InlineData("games", "q=games&lang=en")] // la categoría ya viene en inglés
    [InlineData("juegos", "q=games&lang=en")]
    [InlineData("tortuga", "q=tortuga&lang=es")]
    public void Pixabay_says_in_which_language_it_searches(string term, string expected) =>
        Assert.Contains(expected, PixabayProvider.BuildParameters(new ContentSearchQuery(term)), StringComparison.Ordinal);

    [Fact]
    public async Task Pixabay_stays_silent_without_key_and_explains_a_rejected_one()
    {
        var calls = 0;
        using var http = new HttpClient(new StubHandler((_, _) =>
        {
            calls++;
            return new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = new StringContent("[ERROR 400] Invalid or missing API key") };
        }));
        var ct = TestContext.Current.CancellationToken;

        var none = await new PixabayProvider(http, () => null, _dir).SearchAsync(new ContentSearchQuery("anime"), ct);
        Assert.Empty(none.Items);
        Assert.Null(none.Warning);
        Assert.Equal(0, calls);

        var rejected = await new PixabayProvider(http, () => "mala", _dir).SearchAsync(new ContentSearchQuery("anime"), ct);
        Assert.Contains("clave", rejected.Warning, StringComparison.Ordinal);
        Assert.Null((await new PixabayProvider(http, () => "x", _dir).SearchAsync(new ContentSearchQuery("anime", Page: 9), ct)).Warning);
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

    [Theory]
    [InlineData("lluvia", "rain", "relevance")]
    [InlineData("Juego", "video games", "toplist")]
    [InlineData("animated", "", "toplist")]
    [InlineData("Nissan GT-R", "Nissan GT-R", "relevance")]
    public void Wallhaven_searches_in_english(string term, string expectedQuery, string expectedSorting)
    {
        var (_, query, sorting) = WallhavenProvider.MapQuery(term);
        Assert.Equal((expectedQuery, expectedSorting), (query, sorting));
    }

    [Fact]
    public async Task Workshop_does_not_download_the_catalog_again_for_more_pages()
    {
        var handler = new StubHandler((_, _) => JsonResponse("{}"));
        using var http = new HttpClient(handler);

        await new WorkshopCatalogProvider(http).SearchAsync(new ContentSearchQuery("popular", Page: 2), TestContext.Current.CancellationToken);

        Assert.Empty(handler.Requests);
    }
}
