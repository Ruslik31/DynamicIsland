using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Windows.Threading;
using DynamicIsland;

static class LyricsOfflineProbe
{
    sealed class Capture : HttpMessageHandler
    {
        public readonly ConcurrentBag<Uri> Uris = new();
        public bool Offline;
        public readonly TaskCompletionSource Blocked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource Cancelled = new(TaskCreationOptions.RunContinuationsAsynchronously);
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken token)
        {
            var uri = req.RequestUri!;
            Uris.Add(uri);
            string text = "{}";
            if (uri.Host == "lrclib.net")
            {
                if (uri.Query.Contains("wait"))
                {
                    Blocked.TrySetResult();
                    token.Register(() => Cancelled.TrySetResult());
                    return Task.Delay(Timeout.Infinite, token).ContinueWith<HttpResponseMessage>(
                        _ => throw new OperationCanceledException(token), TaskScheduler.Default);
                }
                if (Offline) throw new HttpRequestException("Temporary outage");
                text = """[{"duration":180,"syncedLyrics":"[00:02]Recovered"}]""";
            }
            if (uri.Host == "music.163.com")
            {
                var name = uri.Query.Contains("Author%20A") ? "A" : "B";
                text = uri.AbsolutePath.Contains("cloudsearch")
                    ? $$"""{"result":{"songs":[{"id":42,"name":"{{name}}","ar":[{"name":"Author"}],"dt":200000}] } }"""
                    : """{"lrc":{"lyric":"[00:02]one\n[00:03]two\n[00:04]three\n[00:05]four"}}""";
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(text) });
        }
    }

    public static int Run()
    {
        var dispatcher = Dispatcher.CurrentDispatcher;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
        var clean = Settings.ResolveLyrics(0, -1, -1);
        if (clean.Enabled || clean.NeedsReview || clean.Sources != LyricSource.Lrclib)
            throw new Exception("New profiles should wait for consent with only LRCLIB selected");
        const LyricSource selected = LyricSource.Deezer | LyricSource.NetEase;
        var legacy = Settings.ResolveLyrics((int)selected, -1, 1);
        if (legacy.Enabled || !legacy.NeedsReview || legacy.Sources != selected ||
            Settings.ResolveLyrics((int)selected, 0, 1).Enabled ||
            Settings.ResolveLyrics((int)selected, (int)LyricSource.All, 1).Enabled ||
            !Settings.ResolveLyrics((int)selected, (int)selected, 0).Enabled)
            throw new Exception("Consent should cover only the exact saved choice, including after upgrade");
        Console.WriteLine("PASS clean profiles and upgrades wait for explicit lyrics consent without losing sources");
        using var capture = new Capture();
        using var http = new HttpClient(capture);
        using var lyrics = new LyricsService(http);
        void Track(string title, LyricSource selected)
        {
            lyrics.Track(title, "Author", selected);
            var sw = Stopwatch.StartNew();
            while (lyrics.IsPending && sw.ElapsedMilliseconds < 8000)
            {
                dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                Thread.Sleep(2);
            }
            if (lyrics.IsPending) throw new Exception("Offline search did not settle");
        }
        const LyricSource pair = LyricSource.Lrclib | LyricSource.NetEase;
        Track("", LyricSource.All);
        if (!capture.Uris.IsEmpty) throw new Exception("A disabled search must send nothing");
        Track("Synthetic", clean.Sources);
        if (capture.Uris.Count != 1 || capture.Uris.Single().Host != "lrclib.net")
            throw new Exception("The first opt-in must be restricted to LRCLIB");
        capture.Uris.Clear();
        Track("Synthetic", LyricSource.All);
        string[] domains = ["lrclib.net", "music.163.com", "api.deezer.com", "c.y.qq.com", "songsearch.kugou.com", "itunes.apple.com"];
        var searches = capture.Uris.Where(uri => uri.Query.Contains("Synthetic") && uri.Query.Contains("Author"));
        if (!searches.Select(uri => uri.Host).ToHashSet().SetEquals(domains))
            throw new Exception("Search terms went to unexpected providers");
        lyrics.Track("wait", "Author", LyricSource.Lrclib);
        if (!capture.Blocked.Task.Wait(3000)) throw new Exception("Delayed search did not start");
        Track("", LyricSource.All);
        if (!capture.Cancelled.Task.Wait(3000) || lyrics.LinesFor(TimeSpan.FromSeconds(180)).Length != 0)
            throw new Exception("Disabling lyrics did not cancel outstanding HTTP");
        Console.WriteLine("PASS requests use the chosen endpoints and stop when disabled");
        capture.Offline = true;
        Track("A", pair);
        if (lyrics.LinesFor(TimeSpan.FromSeconds(180)).Length != 0 || lyrics.LinesFor(TimeSpan.FromSeconds(200)).Length != 4)
            throw new Exception("An unavailable catalogue must preserve other responses and duration matching");
        capture.Offline = false;
        Track("B", pair);
        capture.Uris.Clear();
        Track("A", pair);
        if (lyrics.LinesFor(TimeSpan.FromSeconds(180)).Length != 1)
            throw new Exception("A → B → A did not recover lyrics after an unavailable catalogue came back");
        if (capture.Uris.Count != 1 || capture.Uris.Single().Host != "lrclib.net")
            throw new Exception("A → B → A should retry only the unavailable catalogue");
        capture.Uris.Clear();
        Track("B", pair);
        Track("A", pair);
        if (!capture.Uris.IsEmpty) throw new Exception("Completed results must remain cached");
        Console.WriteLine("PASS partial lyrics recover and retain successful catalogues");
        return 0;
    }
}
