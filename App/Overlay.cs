using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace Sidekick;

internal sealed partial class Overlay : Form
{
    private sealed record Position(int X, int Y);
    private readonly Campaign campaign;
    private readonly System.Windows.Forms.Timer visitTimer = new() { Interval = 5000 };
    private long nextVisitWrite;
    private bool closingAfterFlush;
    private readonly ToolStripMenuItem pass = new("Пропускать клики (Ctrl+Alt+T)");
    private WindowSettings settings = WindowSettings.Load(Store.Folder);
    private readonly WebView2 web = new() { Dock = DockStyle.Fill, TabStop = false, DefaultBackgroundColor = Color.FromArgb(18, 20, 26) };
    private readonly NotifyIcon tray = new();
    private readonly ContextMenuStrip menu = new();
    private readonly ToolStripMenuItem pin = new("Закрепить") { Checked = true };
    private readonly CancellationTokenSource lifetime = new();
    private readonly TradeClient trade = new();
    private readonly Updater updates;
    private readonly List<Keys> registered = [];
    private readonly string page = new Uri(Path.Combine(Store.Root, "renderer", "index.html")).AbsoluteUri;
    private Area area = new();
    private bool ready, busy;
    protected override bool ShowWithoutActivation => true;

    public Overlay(Campaign campaign)
    {
        this.campaign = campaign;
        visitTimer.Tick += (_, _) =>
        {
            if (closingAfterFlush) Close();
            else FlushVisits();
        };
        Text = Store.AppName;
        updates = new(status => Send("update", status), lifetime.Token);
        Icon = new Icon(Path.Combine(Store.Root, "assets", "icon.ico"));
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        TopMost = true;
        BackColor = web.DefaultBackgroundColor;
        Size = LogicalToDeviceUnits(new Size(404, 660));
        MinimumSize = LogicalToDeviceUnits(new Size(340, 420));
        DpiChanged += (_, _) => MinimumSize = LogicalToDeviceUnits(new Size(340, 420));
        Location = Store.Load<Position>("window.json") is { } pos ? new(pos.X, pos.Y) : new(int.MinValue / 2, 0);
        RestorePosition();
        Controls.Add(web);
        menu.Items.Add("Показать Waystone", null, (_, _) => Reveal());
        pin.Click += (_, _) => TogglePin();
        menu.Items.Add(pin);
        pass.Click += (_, _) => ChangeSettings(new(ClickThrough: !settings.ClickThrough));
        menu.Items.Add(pass);
        menu.Items.Add("Выйти из Waystone", null, (_, _) => Close());
        tray.ContextMenuStrip = menu;
        tray.Icon = Icon;
        tray.Text = Text;
        tray.DoubleClick += (_, _) => Reveal();
        tray.Visible = true;
        ResizeEnd += (_, _) => SavePosition();
    }

    // Chromium owns mouse capture. Follow the pointer only during an explicit header/edge drag.
    private bool dragging;
    private async void Drag(int edge)
    {
        if (dragging || edge is < 0 or > 8) return;
        dragging = true;
        var start = MousePosition;
        var box = Bounds;
        var token = lifetime.Token;
        try
        {
            while (MouseButtons.HasFlag(MouseButtons.Left) && !token.IsCancellationRequested)
            {
                var now = MousePosition;
                int dx = now.X - start.X, dy = now.Y - start.Y;
                if (edge == 0) Location = new(box.X + dx, box.Y + dy);
                else
                {
                    int left = edge is 1 or 4 or 7 ? Math.Min(box.Left + dx, box.Right - MinimumSize.Width) : box.Left;
                    int top = edge is 3 or 4 or 5 ? Math.Min(box.Top + dy, box.Bottom - MinimumSize.Height) : box.Top;
                    int right = edge is 2 or 5 or 8 ? Math.Max(box.Right + dx, left + MinimumSize.Width) : box.Right;
                    int bottom = edge is 6 or 7 or 8 ? Math.Max(box.Bottom + dy, top + MinimumSize.Height) : box.Bottom;
                    Bounds = Rectangle.FromLTRB(left, top, right, bottom);
                }
                await Task.Delay(10, token);
            }
            if (!token.IsCancellationRequested) SavePosition();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally { dragging = false; }
    }

    private void SavePosition()
    {
        if (WindowState != FormWindowState.Normal) return;
        try { Store.Save("window.json", new Position(Left, Top)); }
        catch (Exception ex) { Warn(ex.Message); }
    }

    private void RestorePosition()
    {
        if (Screen.AllScreens.Any(s => s.WorkingArea.Contains(Bounds))) return;
        var a = (Screen.PrimaryScreen ?? Screen.AllScreens[0]).WorkingArea;
        int margin = LogicalToDeviceUnits(24);
        Location = new(Math.Max(a.Left, a.Right - Width - margin), a.Top + Math.Clamp(a.Height - Height, 0, margin));
    }

    internal void Dispatch(Action action)
    {
        try { if (!lifetime.IsCancellationRequested) BeginInvoke(action); }
        catch (InvalidOperationException) when (IsDisposed || Disposing || !IsHandleCreated) { }
    }

    internal void Reveal()
    {
        RestorePosition();
        Show();
        Native.Place(Handle, pin.Checked);
    }

    private void TogglePin()
    {
        Native.Place(Handle, !pin.Checked);
        pin.Checked = !pin.Checked;
        Send("pinned", pin.Checked);
    }

    private void Warn(string message)
    {
        tray.ShowBalloonTip(6000, Text, message, ToolTipIcon.Warning);
        Trace.TraceWarning(message);
    }

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        var token = lifetime.Token;
        try
        {
            Native.Place(Handle, true);
            List<string> errors = [];
            foreach (var key in Store.Demo ? Array.Empty<Keys>() : new[] { Keys.O, Keys.P, Keys.D, Keys.T })
            {
                if (Native.RegisterHotKey(Handle, (int)key, 0x4003, (uint)key) != 0) registered.Add(key);
                else errors.Add($"Ctrl+Alt+{key} ({new Win32Exception(Marshal.GetLastWin32Error()).NativeErrorCode})");
            }
            if (errors.Count > 0) Warn("Недоступны: " + string.Join(", ", errors));
            var cache = Path.Combine(Updater.Local, "WebView2");
            var env = await CoreWebView2Environment.CreateAsync(null, cache);
            if (token.IsCancellationRequested) return;
            await web.EnsureCoreWebView2Async(env);
            if (token.IsCancellationRequested) return;
            var core = web.CoreWebView2;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.AreHostObjectsAllowed = false;
            core.Settings.IsZoomControlEnabled = false;
            ApplySettings(settings);
            core.NewWindowRequested += (_, args) => args.Handled = true;
            core.NavigationStarting += (_, args) => { args.Cancel = args.Uri != page; if (!args.Cancel) { ready = false; documentId++; ResetPassives(); } };
            core.WebMessageReceived += Receive;
            var bridge = File.ReadAllText(Path.Combine(Store.Root, "Bridge.js")).Replace("__WAYSTONE_CLICK_KEY__", tools.ClickKey);
            // Extend the existing closure before its API is frozen, without changing Bridge.js.
            const string marker = "const api = {};";
            if (!bridge.Contains(marker)) throw new InvalidDataException("Несовместимая версия моста Waystone.");
            await core.AddScriptToExecuteOnDocumentCreatedAsync(bridge.Replace(marker, """
                let revision, active;
                host.addEventListener('message', ({data}) => {
                  if (data.event === 'boot') {
                    revision = data.payload.revision;
                    active = data.payload.activeBuild;
                  } else if (data.event === 'reloadPlan') location.reload();
                });
                const api = {
                  setBuild: id => { send('setBuild', id, revision, active); return api.boot(); },
                  checkForUpdates: () => send('checkForUpdates'),
                  applyUpdate: () => send('applyUpdate'),
                  setAutoUpdate: value => send('setAutoUpdate', !!value),
                  onUpdate: callback => { listeners.set('update', callback); send('updateStatus'); }
                };
                """).Replace("api.boot =", """
                api.check = (id, value) => send('check', id, value, revision++, active);
                api.resetChecks = () => send('resetChecks', revision++, active);
                api.boot =
                """));
            if (token.IsCancellationRequested) return;
            core.Navigate(page);
            if (Store.Demo)
            {
                Area[] tour = [new("The Riverbank", "G1_1", 1), new("Clearfell", "G1_2", 2), new("Freythorn", "G1_9", 11),
                    new("The Ardura Caravan", "G2_town", 16), new("Traitor's Passage", "G2_3", 19),
                    new("The Azak Bog", "G3_8", 40), new("Square of the Saviour", "G5_17", 60)];
                for (int i = 0; ; i = (i + 1) % tour.Length)
                {
                    campaign.Visit(tour[i].Zone!);
                    Zone(tour[i]);
                    await Task.Delay(4000, token);
                }
            }
            var tracker = new ZoneTracker(Store.Log, value => Dispatch(() => Zone(value)));
            tracker.Whispers += (messages, replay) => Dispatch(() =>
            {
                try { campaign.ApplyWhispers(messages, replay); SendWhispers(); }
                catch (Exception ex) { Warn(ex.Message); }
            });
            tracker.Players += batch => Dispatch(() =>
            {
                try { campaign.ApplyPlayers(batch); }
                catch (Exception ex) { Warn(ex.Message); }
            });
            tracker.Visited += names => Dispatch(() =>
            {
                foreach (var name in names) campaign.Visit(name);
                if (campaign.VisitsPending && !visitTimer.Enabled)
                {
                    visitTimer.Interval = 5000;
                    visitTimer.Start();
                }
            });
            await Task.Run(() => tracker.WatchAsync(token), token);
        }
        catch (Exception) when (token.IsCancellationRequested) { }
        catch (Exception ex) { MessageBox.Show(ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error); Close(); }
    }

    private void FlushVisits()
    {
        visitTimer.Stop();
        try
        {
            campaign.FlushVisits();
            nextVisitWrite = Environment.TickCount64 + 5000;
        }
        catch (Exception ex) { Warn(ex.Message); }
    }
    private void ApplySettings(WindowSettings value)
    {
        Opacity = value.Opacity;
        Native.SetClickThrough(Handle, value);
        if (web.CoreWebView2 != null) web.ZoomFactor = value.Scale;
        pass.Checked = value.ClickThrough;
    }
    private void ChangeSettings(SettingsPatch patch)
    {
        var next = settings.Apply(patch);
        try
        {
            ApplySettings(next);
            settings = next;
            settings.Save(Store.Folder);
        }
        catch (Exception ex) { Warn(ex.Message); }
        Send("settings", settings);
    }
    private void Zone(Area value)
    {
        area = value;
        Send("zone", campaign.Payload(value));
        Send("missedRewards", campaign.MissedRewards);
    }
    private void SendWhispers() => Send("whispers", new { campaign.Whispers, campaign.WhisperUnread });
    private void Send(string name, object payload)
    {
        if (ready && !lifetime.IsCancellationRequested)
            web.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(new { @event = name, payload }, Store.Json));
    }

    private void Receive(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (e.Source != page) return;
        try
        {
            var raw = e.WebMessageAsJson;
            using var doc = JsonDocument.Parse(raw, new() { AllowDuplicateProperties = false });
            var args = doc.RootElement.GetProperty("args");
            var method = doc.RootElement.GetProperty("method").GetString();
            if (method == "passives")
            {
                if (ready) ReceivePassives(doc.RootElement, raw.Length);
                return;
            }
            if (method == "tools")
            {
                if (ready) ReceiveTools(doc.RootElement, raw.Length);
                return;
            }
            if (method is "setBuild" or "check" or "resetChecks")
            {
                try
                {
                    int index = method switch { "check" => 2, "setBuild" => 1, _ => 0 };
                    if (args[index].GetInt64() != campaign.Revision || args[index + 1].GetString() != campaign.ActiveBuild)
                        throw new InvalidOperationException("План изменился. Обновляю данные.");
                    if (method == "setBuild") { campaign.SetBuild(args[0].GetString()); ResetPassives(); }
                    else if (method == "check") campaign.Check(args[0].GetString()!, args[1].GetBoolean());
                    else campaign.Reset();
                    Zone(area);
                }
                catch { if (method != "setBuild") Send("reloadPlan", true); throw; }
                return;
            }
            switch (method)
            {
                case "importBuild":
                case "deleteBuild":
                case "setLevel":
                case "clearLevelOverride":
                    var reply = args[0].GetString();
                    if (reply == null || !reply.StartsWith("profile:", StringComparison.Ordinal)) break;
                    try
                    {
                        if (method is "setLevel" or "clearLevelOverride")
                        {
                            if (method == "setLevel") campaign.SetLevel(args[1].GetInt32());
                            else campaign.ClearLevelOverride();
                            Send(reply, new { ok = true, campaign.Level, campaign.LevelManual, campaign.Character, nowSteps = campaign.NowSteps(area) });
                            Zone(area);
                            break;
                        }
                        var value = args[1].ValueKind == JsonValueKind.String ? args[1].GetString()! : "";
                        if (method == "importBuild")
                        {
                            var info = campaign.ImportBuild(value);
                            ResetPassives();
                            Send(reply, new { ok = true, info.Id, name = info.Name.Ru });
                        }
                        else
                        {
                            campaign.DeleteBuild(value);
                            ResetPassives();
                            Send(reply, new { ok = true });
                            Zone(area);
                        }
                    }
                    catch (Exception ex)
                    {
                        var error = ex is FormatException or InvalidDataException or ArgumentException
                            ? ex.Message : "Не удалось изменить профиль. Проверь доступ к папке Waystone и свободное место.";
                        Send(reply, new { ok = false, error });
                    }
                    break;
                case "boot":
                    var firstBoot = !ready;
                    ready = true;
                    Send("boot", new { plan = campaign.Plan(), campaign.Builds, campaign.ActiveBuild, campaign.Revision,
                        campaign.Level, campaign.LastFieldZone, nowSteps = campaign.NowSteps(area),
                        campaign.Character, campaign.LevelManual, deaths = campaign.DeathsFor(area),
                        campaign.Whispers, campaign.WhisperUnread,
                        state = new { @checked = campaign.Checks }, pinned = pin.Checked, logPath = Store.Log, Store.Demo,
                        version = Updater.VersionText, autoUpdate = updates.Auto, campaign.MissedRewards, settings });
                    Zone(area);
                    if (firstBoot && updates.Auto) _ = updates.CheckAsync();
                    break;
                case "setSettings": ChangeSettings(args[0].Deserialize<SettingsPatch>(Store.Json) ?? new()); break;
                case "updateStatus": updates.Replay(); break;
                case "checkForUpdates": _ = updates.CheckAsync(force: true); break;
                case "setAutoUpdate": updates.SetAuto(args[0].GetBoolean()); break;
                case "applyUpdate": _ = updates.InstallAsync(() => Dispatch(Close)); break;

                case "markWhisperRead": campaign.MarkWhisperRead(args[0].GetInt32()); SendWhispers(); break;
                case "clearWhispers": campaign.ClearWhispers(); SendWhispers(); break;
                case "copyText": Clipboard.SetText(args[0].GetString()!); break;
                case "priceCheck": Price(); break;
                case "openLogFolder" when Store.Demo: Warn("В демо нет игрового лога. / No game log in demo."); break;
                case "openLogFolder": Process.Start("explorer.exe", $"/select,\"{Path.GetFullPath(Store.Log)}\"")?.Dispose(); break;
                case "drag": Drag(args[0].GetInt32()); break;
                case "pin": TogglePin(); break;
                case "hide": Hide(); break;
                case "quit": Dispatch(Close); break;
            }
        }
        catch (JsonException) { Trace.TraceWarning("Invalid WebView message."); }
        catch (Exception ex) { Warn(ex.Message); }
    }

    private async void Price()
    {
        if (busy || !ready) return;
        busy = true;
        var token = lifetime.Token;
        try
        {
            if (Store.Demo) throw new InvalidOperationException("Проверка цен отключена в демо. / Price check disabled in demo.");
            Send("price", new { status = "loading", item = (object?)null, listings = Array.Empty<object>(), error = (string?)null });
            var text = Clipboard.GetText();
            if (text.Length < 10) throw new FormatException("Скопируй предмет в игре (Ctrl+C по предмету) и нажми снова");
            Send("price", await trade.CheckAsync(text, token));
        }
        catch (Exception ex) { Send("price", new { status = "error", item = (object?)null, listings = Array.Empty<object>(), error = ex.Message }); }
        finally { busy = false; }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x0312)
        {
            switch ((Keys)(int)m.WParam)
            {
                case Keys.O: if (Visible) Hide(); else Reveal(); break;
                case Keys.P: TogglePin(); break;
                case Keys.D: Price(); break;
                case Keys.T: ChangeSettings(new(ClickThrough: !settings.ClickThrough)); break;
            }
            return;
        }
        base.WndProc(ref m);
        if (m.Msg == 0x007E && IsHandleCreated) Dispatch(RestorePosition);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        // Drain the last batch without blocking the UI or writing twice within five seconds.
        long remaining = nextVisitWrite - Environment.TickCount64;
        if (Store.Demo || !campaign.VisitsPending || remaining <= 0 || e.CloseReason != CloseReason.UserClosing) return;
        e.Cancel = true;
        closingAfterFlush = true;
        Hide();
        visitTimer.Stop();
        visitTimer.Interval = (int)remaining;
        visitTimer.Start();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        lifetime.Cancel();
        if (!Store.Demo) FlushVisits();
        visitTimer.Dispose();
        SavePosition();
        foreach (var key in registered)
            if (Native.UnregisterHotKey(Handle, (int)key) == 0) Trace.TraceError(new Win32Exception(Marshal.GetLastWin32Error()).Message);
        tray.Dispose();
        menu.Dispose();
        trade.Dispose();
        lifetime.Dispose();
        Icon?.Dispose();
        base.OnFormClosed(e);
    }
}
