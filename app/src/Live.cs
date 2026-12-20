using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace PRDemoViewer
{
    // A round on the air, as a relay lists it (PR Live, PROTOCOL.md).
    [DataContract]
    sealed class LiveRound
    {
        [DataMember] public string id { get; set; }
        [DataMember] public string server { get; set; }
        [DataMember] public string round { get; set; }
        [DataMember] public string serverName { get; set; }
        [DataMember] public string map { get; set; }
        [DataMember] public long started { get; set; }      // Unix seconds
        [DataMember] public long elapsedSec { get; set; }
        [DataMember] public int viewers { get; set; }
        [DataMember] public int limit { get; set; }
        [DataMember] public int delaySec { get; set; }
        [DataMember] public long size { get; set; }
        [DataMember] public bool finished { get; set; }

        public bool Full => !finished && limit > 0 && viewers >= limit;
        public DateTime StartedLocal => new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(started).ToLocalTime();
    }

    [DataContract]
    sealed class LiveList
    {
        [DataMember] public string relay { get; set; }
        [DataMember] public LiveRound[] lives { get; set; }
    }

    // A relay: where game servers send their rounds and viewers get them.
    static class Relay
    {
        // Ours. Anyone can run one; the player types its address.
        public const string Default = "live.realitybrasil.org";

        static readonly HttpClient quick = Web(TimeSpan.FromSeconds(15));
        public static readonly HttpClient Streams = Web(Timeout.InfiniteTimeSpan);

        static HttpClient Web(TimeSpan timeout)
        {
            var client = new HttpClient { Timeout = timeout };
            client.DefaultRequestHeaders.Add("User-Agent", "PR-Demo-Viewer");
            return client;
        }

        // What the player typed as a web address: a name gets https, an IP or localhost gets http.
        // Null when it is no address at all.
        public static Uri Address(string typed)
        {
            typed = (typed ?? "").Trim().TrimEnd('/');
            if (typed.Length == 0) return null;
            if (!typed.Contains("://"))
            {
                string host = Regex.Replace(typed.Split('/')[0], @":\d+$", "").Trim('[', ']');
                IPAddress ip;
                bool plain = host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || IPAddress.TryParse(host, out ip);
                typed = (plain ? "http://" : "https://") + typed;
            }
            Uri uri;
            if (!Uri.TryCreate(typed + "/", UriKind.Absolute, out uri) || (uri.Scheme != "http" && uri.Scheme != "https")
                || string.IsNullOrEmpty(uri.Host))
                return null;
            return uri;
        }

        static async Task<T> Get<T>(Uri relay, string path)
        {
            using (HttpResponseMessage answer = await quick.GetAsync(new Uri(relay, path)))
            {
                if (answer.StatusCode == HttpStatusCode.NotFound) return default(T);
                answer.EnsureSuccessStatusCode();
                using (Stream body = await answer.Content.ReadAsStreamAsync())
                    return (T)new DataContractJsonSerializer(typeof(T)).ReadObject(body);
            }
        }

        public static Task<LiveList> List(Uri relay) => Get<LiveList>(relay, "v1/live");

        // Null when the relay does not have it (any more).
        public static Task<LiveRound> Info(Uri relay, string server, string round) =>
            Get<LiveRound>(relay, "v1/live/" + Uri.EscapeDataString(server) + "/" + Uri.EscapeDataString(round));
    }

    // A round being received into a file of its own, which grows as the round goes on and is a whole
    // demo once it is over. It goes on where the file ends, so a download stopped and started again
    // only gets what it lacks.
    sealed class LiveDownload
    {
        public enum Trouble { None, Full, TooMany, Unreachable, Gone }

        public readonly Uri Address;
        public LiveRound Round { get; private set; }
        public readonly string Path;
        public long Received { get; private set; }
        public long FirstSize { get; private set; } = -1;    // what the relay had when this started: the start to catch up on
        public bool CaughtUp => FirstSize >= 0 && Received >= FirstSize;
        public bool Complete { get; private set; }
        public Trouble Problem { get; private set; }
        public bool Running => stop != null && !stop.IsCancellationRequested && !Complete && Problem != Trouble.Gone;

        // On the thread that made the download, at most a few times a second.
        public event Action Changed;

        readonly SynchronizationContext owner = SynchronizationContext.Current;
        CancellationTokenSource stop;
        DateTime lastRaise;
        int late;       // 1 while a Changed waits for the end of the 250 ms

        public LiveDownload(Uri relay, LiveRound round, string data)
        {
            Address = relay;
            Round = round;
            Path = System.IO.Path.Combine(Folder(data), Safe(round.server), Safe(round.round) + ".bf2demo");
        }

        // Where rounds are received; each server has a folder of its own in it.
        public static string Folder(string data) => System.IO.Path.Combine(data, "live");

        static string Safe(string name) => Regex.Replace(name ?? "", @"[^A-Za-z0-9_.-]", "_").TrimStart('.');

        public void Start()
        {
            if (Running) return;
            stop = new CancellationTokenSource();
            CancellationToken token = stop.Token;
            Task.Run(() => Run(token));
        }

        public void Stop()
        {
            stop?.Cancel();
            Raise(true);
        }

        void Raise(bool now)
        {
            if (!now && (DateTime.UtcNow - lastRaise).TotalMilliseconds < 250)
            {
                // Too soon: one comes when the 250 ms are over, or the last change (such as the start
                // having all arrived) would wait for the next bytes, which may be long in coming.
                if (Interlocked.CompareExchange(ref late, 1, 0) == 0)
                    Task.Delay(250).ContinueWith(_ => { Interlocked.Exchange(ref late, 0); Raise(true); });
                return;
            }
            lastRaise = DateTime.UtcNow;
            if (owner != null) owner.Post(_ => Changed?.Invoke(), null);
            else Changed?.Invoke();
        }

        void Set(Trouble problem)
        {
            if (Problem == problem) return;
            Problem = problem;
            Raise(true);
        }

        async Task Run(CancellationToken token)
        {
            try
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path));
                using (var file = new FileStream(Path, FileMode.OpenOrCreate, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
                {
                    file.Seek(0, SeekOrigin.End);
                    Received = file.Length;
                    while (!token.IsCancellationRequested)
                    {
                        try
                        {
                            if (await Pass(file, token)) return;
                        }
                        catch (Exception) when (!token.IsCancellationRequested)     // the network, or a relay that answers nonsense
                        {
                            Set(Trouble.Unreachable);
                            await Task.Delay(3000, token);
                        }
                    }
                }
            }
            catch (Exception) when (token.IsCancellationRequested) { }       // stopped
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                Set(Trouble.Unreachable);       // the file cannot be written: nothing to retry
            }
        }

        // One connection: the round's state, then the bytes from where the file ends. True when there is
        // nothing more to do.
        async Task<bool> Pass(FileStream file, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            LiveRound round = await Relay.Info(Address, Round.server, Round.round);
            if (round == null) { Set(Trouble.Gone); return true; }
            Round = round;
            if (FirstSize < 0) FirstSize = round.size;
            if (Received > round.size)       // another round of the same name: start it over
            {
                file.SetLength(0);
                Received = 0;
            }
            if (round.finished && Received >= round.size)
            {
                Complete = true;
                Problem = Trouble.None;
                Raise(true);
                return true;
            }
            Raise(true);

            string path = "v1/live/" + Uri.EscapeDataString(round.server) + "/" + Uri.EscapeDataString(round.round) +
                          "/stream?from=" + Received;
            using (var quiet = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                quiet.CancelAfter(TimeSpan.FromSeconds(30));         // a relay that never answers
                using (HttpResponseMessage answer = await Relay.Streams.GetAsync(new Uri(Address, path),
                                                           HttpCompletionOption.ResponseHeadersRead, quiet.Token))
                using (quiet.Token.Register(answer.Dispose))      // a read that waits forever ends with the answer
                {
                    if ((int)answer.StatusCode == 503 || (int)answer.StatusCode == 429)
                    {
                        Set((int)answer.StatusCode == 503 ? Trouble.Full : Trouble.TooMany);
                        await Task.Delay(15000, token);
                        return false;
                    }
                    if (answer.StatusCode == HttpStatusCode.NotFound) { Set(Trouble.Gone); return true; }
                    answer.EnsureSuccessStatusCode();
                    Set(Trouble.None);
                    using (Stream body = await answer.Content.ReadAsStreamAsync())
                    {
                        var buffer = new byte[64 * 1024];
                        quiet.CancelAfter(TimeSpan.FromSeconds(75));     // the relay sends something, or ends, within 30 s
                        for (int n; (n = await body.ReadAsync(buffer, 0, buffer.Length, quiet.Token)) > 0;)
                        {
                            file.Write(buffer, 0, n);
                            file.Flush();
                            Received += n;
                            quiet.CancelAfter(TimeSpan.FromSeconds(75));
                            Raise(false);
                        }
                    }
                }
            }
            Raise(true);
            return false;
        }

        // A copy of what has arrived, for the viewer to open while this goes on writing: a demo cut where
        // the copy ends. A round already over needs none.
        public string Snapshot(string data)
        {
            if (Complete) return Path;
            string copy = System.IO.Path.Combine(Folder(data), "watching.bf2demo");
            long size = Received;
            using (var source = new FileStream(Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var target = new FileStream(copy, FileMode.Create, FileAccess.Write, FileShare.Read))
            {
                var buffer = new byte[1 << 20];
                for (long left = size; left > 0;)
                {
                    int n = source.Read(buffer, 0, (int)Math.Min(buffer.Length, left));
                    if (n <= 0) break;
                    target.Write(buffer, 0, n);
                    left -= n;
                }
            }
            return copy;
        }
    }
}
