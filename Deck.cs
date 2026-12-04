using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Windows.Media.Control;
using Windows.Storage.Streams;

using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
using Status = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;

class Deck {
    const int PressFrames = 16;
    const int PressFps = 60;
    const string Id = "com.spidergames.yandexmusic";
    static readonly JavaScriptSerializer Json = new JavaScriptSerializer();
    static readonly Stopwatch Clock = Stopwatch.StartNew();
    static readonly string[] Actions = { "previous", "toggle", "next", "cover", "like", "dislike", "louder", "quieter" };
    readonly Dictionary<string, Key> keys = new Dictionary<string, Key>();
    Task<bool> rating;
    readonly Music music = new Music();
    readonly Music controls = new Music();
    Task mediaPoll;

    sealed class Key {
        public string Action, LastImage;
        public bool Glass;
        public long PressedAt = -1000;
    }

    sealed class Music : IDisposable {
        GlobalSystemMediaTransportControlsSessionManager manager;
        Session session;
        public bool Playing, Available;
        public string Title = "";
        public Bitmap Art;
        public int ArtRevision;
        long retryArt;
        string artKey;

        public async Task Refresh() {
            if (manager == null)
                manager = await Winrt(GlobalSystemMediaTransportControlsSessionManager.RequestAsync());
            var chosen = manager.GetSessions().Where(s => IsYandex(s.SourceAppUserModelId))
                .Select(s => new { Session = s, Info = s.GetPlaybackInfo() })
                .Where(s => s.Info != null)
                .OrderByDescending(s => s.Info.PlaybackStatus == Status.Playing ? 2 :
                    s.Info.PlaybackStatus == Status.Paused ? 1 : 0).FirstOrDefault();
            session = chosen == null ? null : chosen.Session;
            Available = session != null;
            Playing = Available && chosen.Info.PlaybackStatus == Status.Playing;
        }

        public async Task RefreshArt() {
            if (!Available) {
                Title = "";
                artKey = null;
                ReplaceArt(null);
                return;
            }
            var data = await Winrt(session.TryGetMediaPropertiesAsync());
            Title = data.Title ?? "";
            var key = session.SourceAppUserModelId + "\n" + Title + "\n" + data.Artist + "\n" + data.AlbumTitle;
            if (artKey != key) {
                ReplaceArt(null);
                retryArt = 0;
                artKey = key;
            }
            if (Art != null || Clock.ElapsedMilliseconds < retryArt || data.Thumbnail == null) return;
            retryArt = Clock.ElapsedMilliseconds + 1500;
            using (var stream = await Winrt(data.Thumbnail.OpenReadAsync())) {
                if (stream.Size == 0 || stream.Size > 8 * 1024 * 1024) return;
                using (var reader = new DataReader(stream.GetInputStreamAt(0))) {
                    var bytes = new byte[await Winrt(reader.LoadAsync((uint)stream.Size))];
                    reader.ReadBytes(bytes);
                    using (var buffer = new MemoryStream(bytes))
                    using (var image = Image.FromStream(buffer)) {
                    if (image.Width > 4096 || image.Height > 4096) return;
                    var tile = new Bitmap(144, 144);
                    using (var g = Graphics.FromImage(tile)) {
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        int edge = Math.Min(image.Width, image.Height);
                        g.DrawImage(image, new Rectangle(0, 0, 144, 144),
                            (image.Width-edge)/2, (image.Height-edge)/2, edge, edge, GraphicsUnit.Pixel);
                    }
                    ReplaceArt(tile);
                    }
                }
            }
        }

        static bool IsYandex(string id) {
            var name = id.ToLowerInvariant();
            return (name.Contains("yandex") && name.Contains("music")) || name.Contains("яндекс музык");
        }

        public async Task<bool> Press(string action) {
            if (action == "louder" || action == "quieter")
                return PlayerControls.AdjustVolume(action == "louder" ? .05f : -.05f);
            await Refresh();
            if (session == null) return false;
            if (action == "next") return await Winrt(session.TrySkipNextAsync());
            if (action == "previous") return await Winrt(session.TrySkipPreviousAsync());
            if (Playing) return await Winrt(session.TryPauseAsync());
            return await Winrt(session.TryPlayAsync());
        }

        void ReplaceArt(Bitmap next) {
            if (Art == next) return;
            if (Art != null) Art.Dispose();
            Art = next;
            ArtRevision++;
        }
        public void Reset() { manager = null; session = null; }
        public void Dispose() { ReplaceArt(null); }
    }

    static int Main(string[] args) {
        try {
            if (args.Length == 1 && args[0] == "--check-rating-focus")
                return PlayerControls.Rate(true, true) ? 0 : 1;
            if (args.Length == 2 && args[0] == "--rate") {
                if (args[1] != "like" && args[1] != "dislike") return 2;
                return PlayerControls.Rate(args[1] == "like") ? 0 : 1;
            }
            if (args.Length == 2 && args[0] == "--assets") {
                MakeAssets(args[1]);
                return 0;
            }
            if (args.Length == 1 && args[0] == "--probe") {
                using (var music = new Music()) {
                    music.Refresh().GetAwaiter().GetResult();
                    music.RefreshArt().GetAwaiter().GetResult();
                    Console.WriteLine("Yandex session: {0}; playing: {1}; cover: {2}",
                        music.Available, music.Playing, music.Art != null);
                }
                return 0;
            }
            var options = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i + 1 < args.Length; i += 2) options[args[i]] = args[i + 1];
            int port;
            if (!options.ContainsKey("-port") || !Int32.TryParse(options["-port"], out port) ||
                port < 1 || port > 65535 || !options.ContainsKey("-pluginUUID") ||
                !options.ContainsKey("-registerEvent")) return 2;
            var deck = new Deck();
            deck.Run(port, options["-registerEvent"], options["-pluginUUID"]).GetAwaiter().GetResult();
            return 0;
        } catch (Exception ex) {
            Console.Error.WriteLine(ex);
            return 1;
        }
    }

    async Task Run(int port, string registerEvent, string uuid) {
        bool preciseTiming = false;
        try {
            using (var socket = new ClientWebSocket())
            using (var display = new DisplayMedia()) {
                socket.Options.Proxy = null;
                using (var timeout = new CancellationTokenSource(5000))
                    await socket.ConnectAsync(new Uri("ws://127.0.0.1:" + port), timeout.Token);
                await Send(socket, new { @event = registerEvent, uuid = uuid });
                var read = Receive(socket);
                long nextPoll = 0, nextArt = 0;
                while (socket.State == WebSocketState.Open) {
                    if (read.IsCompleted) {
                        var message = await read;
                        if (message == null) break;
                        await Handle(message);
                        read = Receive(socket);
                    }

                    if (rating != null && rating.IsCompleted) rating = null;
                    var now = Clock.ElapsedMilliseconds;
                    if (mediaPoll != null && mediaPoll.IsCompleted) {
                        await mediaPoll;
                        display.Update(music);
                        mediaPoll = null;
                    }
                    if (mediaPoll == null && keys.Count > 0 && now >= nextPoll) {
                        bool loadArt = now >= nextArt && keys.Values.Any(k => k.Action == "cover");
                        if (loadArt) nextArt = now + 800;
                        nextPoll = now + 300;
                        mediaPoll = Task.Run(() => PollMedia(loadArt));
                    }

                    int wait = keys.Count == 0 ? 1000 : 80;
                    bool animating = false;
                    long tick = Clock.ElapsedMilliseconds;
                    foreach (var entry in keys) {
                        var key = entry.Value;
                        if (read.IsCompleted) break;
                        long elapsed = tick - key.PressedAt;
                        int index = (int)Math.Min(PressFrames, elapsed * PressFps / 1000);
                        int frame = index < PressFrames ? index : -1;
                        if (frame >= 0) {
                            animating = true;
                            long next = key.PressedAt + ((frame + 1) * 1000 + PressFps - 1) / PressFps;
                            wait = Math.Min(wait, (int)Math.Max(1, next - Clock.ElapsedMilliseconds));
                        }
                        bool showsPlayback = key.Action == "cover" || key.Action == "toggle";
                        bool playing = showsPlayback && display.Playing;
                        string visual = frame + "|" + display.Available + "|" + playing + "|" + key.Glass + "|" +
                            (key.Action == "cover" ? display.ArtRevision : 0);
                        if (key.LastImage == visual) continue;
                        using (var tile = Render(key.Action, display.Available, playing,
                            key.Action == "cover" && display.Available ? display.Art : null, key.Glass, frame))
                        using (var png = new MemoryStream()) {
                            tile.Save(png, ImageFormat.Png);
                            await Send(socket, new { @event = "setImage", context = entry.Key,
                                payload = new { image = "data:image/png;base64," + Convert.ToBase64String(png.ToArray()), target = 0 } });
                        }
                        key.LastImage = visual;
                    }
                    if (read.IsCompleted) continue;
                    if (animating && !preciseTiming) preciseTiming = timeBeginPeriod(1) == 0;
                    if (!animating && preciseTiming) {
                        timeEndPeriod(1);
                        preciseTiming = false;
                    }
                    await Task.WhenAny(read, Task.Delay(wait));
                }
            }
        } finally {
            if (preciseTiming) timeEndPeriod(1);
            if (mediaPoll != null) mediaPoll.GetAwaiter().GetResult();
            music.Dispose();
            controls.Dispose();
        }
    }

    [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint period);
    [DllImport("winmm.dll")] static extern uint timeEndPeriod(uint period);

    async Task PollMedia(bool loadArt) {
        try {
            await music.Refresh();
            if (loadArt) await music.RefreshArt();
        } catch (Exception) {
            music.Reset();
            music.Available = music.Playing = false;
        }
    }

    sealed class DisplayMedia : IDisposable {
        public bool Available, Playing;
        public int ArtRevision = -1;
        public Bitmap Art;
        public void Update(Music source) {
            Available = source.Available;
            Playing = source.Playing;
            if (ArtRevision == source.ArtRevision) return;
            ArtRevision = source.ArtRevision;
            Dispose();
            Art = source.Art == null ? null : (Bitmap)source.Art.Clone();
        }
        public void Dispose() { if (Art != null) Art.Dispose(); }
    }

    async Task Handle(Dictionary<string, object> message) {
        var evt = Field(message, "event");
        var context = Field(message, "context");
        var action = Field(message, "action");
        var payload = ObjectField(message, "payload");
        if (evt == "sendToPlugin") context = Field(payload, "keyContext");
        if (context == "") return;
        if (evt == "willDisappear") { keys.Remove(context); return; }
        var settings = ObjectField(payload, "settings");
        if (evt == "willAppear" && action.StartsWith(Id + ".", StringComparison.Ordinal)) {
            var kind = action.Substring(Id.Length + 1);
            if (Actions.Contains(kind))
                keys[context] = new Key { Action = kind, Glass = Field(settings, "design") == "glass" };
        }
        Key key;
        if (!keys.TryGetValue(context, out key)) return;
        if (evt == "didReceiveSettings") key.Glass = Field(settings, "design") == "glass";
        if (evt == "sendToPlugin" && action == Id + "." + key.Action) {
            var design = Field(payload, "design");
            if (design == "glass" || design == "classic") key.Glass = design == "glass";
        }
        if (evt != "keyDown") return;
        if (key.Action == "like" || key.Action == "dislike") {
            if (rating == null || rating.IsCompleted) {
                key.PressedAt = Clock.ElapsedMilliseconds;
                rating = RunRating(key.Action);
            }
            return;
        }
        try { await controls.Press(key.Action); }
        catch (Exception) { controls.Reset(); }
        key.PressedAt = Clock.ElapsedMilliseconds;
    }

    static Task<bool> RunRating(string action) {
        return Task.Run(() => {
            try {
                var info = new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, "--rate " + action) {
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                using (var worker = Process.Start(info)) {
                    if (worker.WaitForExit(2200)) return worker.ExitCode == 0;
                    if (!worker.HasExited) worker.Kill();
                    return false;
                }
            } catch (Exception) { return false; }
        });
    }

    static Dictionary<string, object> ObjectField(Dictionary<string, object> message, string key) {
        object value;
        return message.TryGetValue(key, out value)
            ? value as Dictionary<string, object> ?? new Dictionary<string, object>()
            : new Dictionary<string, object>();
    }

    static string Field(Dictionary<string, object> message, string key) {
        object value;
        return message.TryGetValue(key, out value) ? value as string ?? "" : "";
    }

    static async Task<T> Winrt<T>(Windows.Foundation.IAsyncOperation<T> operation) {
        long until = Clock.ElapsedMilliseconds + 2800;
        while ((int)operation.Status == 0 && Clock.ElapsedMilliseconds < until)
            await Task.Delay(10);
        if ((int)operation.Status == 0) {
            operation.Cancel();
            throw new TimeoutException();
        }
        return operation.GetResults();
    }

    static async Task Send(ClientWebSocket socket, object message) {
        using (var timeout = new CancellationTokenSource(2500))
            await socket.SendAsync(new ArraySegment<byte>(Encoding.UTF8.GetBytes(Json.Serialize(message))),
                WebSocketMessageType.Text, true, timeout.Token);
    }

    static async Task<Dictionary<string, object>> Receive(ClientWebSocket socket) {
        var buffer = new byte[4096];
        using (var message = new MemoryStream()) {
            WebSocketReceiveResult part;
            do {
                part = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), CancellationToken.None);
                if (part.MessageType == WebSocketMessageType.Close) return null;
                if (part.MessageType != WebSocketMessageType.Text || message.Length + part.Count > 262144)
                    throw new InvalidDataException("Invalid deck message");
                message.Write(buffer, 0, part.Count);
            } while (!part.EndOfMessage);
            return Json.Deserialize<Dictionary<string, object>>(Encoding.UTF8.GetString(message.ToArray()));
        }
    }

    static Bitmap Render(string action, bool active, bool playing, Bitmap cover, bool glass, int frame = -1) {
        var image = new Bitmap(144, 144, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(image)) {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var dark = Color.FromArgb(11, 12, 21);
            var accent = action == "previous" ? Color.FromArgb(157, 145, 255) :
                action == "next" ? Color.FromArgb(114, 240, 218) : Color.FromArgb(255, 215, 125);
            if (action == "like") accent = Color.FromArgb(255,131,177);
            if (action == "dislike") accent = Color.FromArgb(248,145,131);
            if (action == "louder" || action == "quieter") accent = Color.FromArgb(124,193,255);
            if (!active && frame < 0) accent = Color.FromArgb(128, 138, 158);
            if (!glass) using (var bg = new LinearGradientBrush(new Rectangle(0,0,144,144),
                Color.FromArgb(31,35,55), dark, 53f)) g.FillRectangle(bg, 0,0,144,144);
            if (cover != null) {
                g.DrawImageUnscaled(cover, 0, 0);
                using (var shade = new LinearGradientBrush(new Rectangle(0,0,144,144),
                    Color.FromArgb(12, dark), Color.FromArgb(218, dark), 90f))
                    g.FillRectangle(shade, 0,0,144,144);
            }
            if (glass) DrawGlass(g, accent, cover != null);
            else {
                using (var orbit = new Pen(Color.FromArgb(85, accent), 2))
                    g.DrawEllipse(orbit, 16,16,112,112);
                using (var line = new Pen(accent, 3)) {
                    line.StartCap = line.EndCap = LineCap.Round;
                    g.DrawArc(line, 16,16,112,112, 218, 104);
                    g.DrawArc(line, 16,16,112,112, 68, 44);
                }
            }
            if (frame >= 0) {
                float progress = frame / (float)(PressFrames - 1);
                using (var ring = new Pen(Color.FromArgb((int)(220 * (1 - progress)), accent), 4))
                    g.DrawEllipse(ring, 31 - 20 * progress, 31 - 20 * progress,
                        82 + 40 * progress, 82 + 40 * progress);
                float scale = 1 - .16f * (float)Math.Sin(Math.PI * progress);
                g.TranslateTransform(72, 72);
                g.ScaleTransform(scale, scale);
                g.TranslateTransform(-72, -72);
            }
            using (var ink = new SolidBrush(active ? Color.White : Color.FromArgb(216,220,231))) {
                if (action == "next" || action == "previous") {
                    if (action == "previous") {
                        g.TranslateTransform(144,0);
                        g.ScaleTransform(-1,1);
                    }
                    g.FillPolygon(ink, new [] {new Point(53,49),new Point(87,72),new Point(53,95)});
                    g.FillRectangle(ink, 89,51,7,42);
                } else if (action == "like" || action == "dislike") {
                    using (var heart = new GraphicsPath()) {
                        heart.StartFigure();
                        heart.AddBezier(72,98, 65,91, 44,78, 44,63);
                        heart.AddBezier(44,63, 44,48, 62,43, 72,57);
                        heart.AddBezier(72,57, 82,43, 100,48, 100,63);
                        heart.AddBezier(100,63, 100,78, 79,91, 72,98);
                        heart.CloseFigure();
                        if (action == "like") g.FillPath(ink, heart);
                        else using (var pen = new Pen(ink, 5)) {
                            g.DrawPath(pen, heart);
                            g.DrawLine(pen, 44,97, 100,45);
                        }
                    }
                } else if (action == "louder" || action == "quieter") {
                    g.FillPolygon(ink, new [] {new Point(42,64),new Point(54,64),new Point(70,50),
                        new Point(70,94),new Point(54,80),new Point(42,80)});
                    using (var pen = new Pen(ink, 5)) {
                        pen.StartCap = pen.EndCap = LineCap.Round;
                        g.DrawLine(pen, 82,72, 101,72);
                        if (action == "louder") g.DrawLine(pen, 91,63, 91,81);
                    }
                } else if (action == "cover" && cover == null) {
                    g.FillEllipse(ink, 51,79,20,16);
                    g.FillRectangle(ink, 66,48,7,40);
                    g.FillPolygon(ink, new [] {new Point(69,48),new Point(91,55),new Point(91,65),new Point(69,58)});
                } else if (playing) {
                    g.FillRectangle(ink, 55,50,12,44);
                    g.FillRectangle(ink, 77,50,12,44);
                } else {
                    g.FillPolygon(ink, new [] {new Point(57,48),new Point(92,72),new Point(57,96)});
                }
            }
        }
        return image;
    }

    static void DrawGlass(Graphics g, Color accent, bool hasCover) {
        var bounds = new RectangleF(11, 11, 122, 122);
        using (var tile = new GraphicsPath()) {
            const float edge = 50;
            tile.AddArc(11, 11, edge, edge, 180, 90);
            tile.AddArc(83, 11, edge, edge, 270, 90);
            tile.AddArc(83, 83, edge, edge, 0, 90);
            tile.AddArc(11, 83, edge, edge, 90, 90);
            tile.CloseFigure();
            using (var pane = new LinearGradientBrush(bounds,
                Color.FromArgb(hasCover ? 28 : 64, accent),
                Color.FromArgb(hasCover ? 45 : 57, 21, 33, 57), 135f))
                g.FillPath(pane, tile);
            var clipped = g.Save();
            g.SetClip(tile, CombineMode.Intersect);
            using (var reflection = new LinearGradientBrush(new RectangleF(11, 11, 122, 82),
                Color.FromArgb(110, 249, 253, 255), Color.FromArgb(0, Color.White), 112f)) {
                using (var sheen = new GraphicsPath()) {
                    sheen.AddBezier(9, 18, 60, -8, 118, 11, 143, 37);
                    sheen.AddBezier(143, 37, 107, 28, 62, 92, 9, 58);
                    sheen.CloseFigure();
                    g.FillPath(reflection, sheen);
                }
            }
            g.Restore(clipped);
            using (var rim = new LinearGradientBrush(new RectangleF(9, 9, 126, 126),
                Color.FromArgb(223, 239, 251, 255), Color.FromArgb(103, accent), 66f))
            using (var line = new Pen(rim, 2.4f)) g.DrawPath(line, tile);
        }
    }

    static void MakeAssets(string folder) {
        Directory.CreateDirectory(folder);
        foreach (var action in Actions) {
            using (var bitmap = Render(action, true, false, null, false))
                bitmap.Save(Path.Combine(folder, action + ".png"), ImageFormat.Png);
            using (var bitmap = Render(action, true, false, null, true))
                bitmap.Save(Path.Combine(folder, "glass-" + action + ".png"), ImageFormat.Png);
        }
    }
}
