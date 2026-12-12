using System.IO.Compression;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;

namespace Sidekick;

internal sealed class Updater(Action<object> notify, CancellationToken lifetime)
{
    public static readonly string VersionText = typeof(Updater).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];
    public static readonly string Local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Store.AppName);
    public static readonly string Work = Path.Combine(Local, "update");
    private const string Zip = "Waystone-win-x64.zip";
    private const string Repo = "kettarry/waystone";
    private const string SettingsFile = "updates.json";
    private sealed record Settings(bool Auto = true, DateTimeOffset Checked = default, string? Latest = null, string? Error = null);
    private Settings settings = Store.Load<Settings>(SettingsFile) ?? new();
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false });
    private object status = new { state = "idle" };
    private bool busy;
    public bool Auto => !Store.Demo && settings.Auto;
    private const string DemoError = "Обновления отключены в демо. / Updates disabled in demo.";
    public void Replay() => notify(status);
    private void Report(string state, int progress = 0, string? error = null)
    {
        status = new { state, version = settings.Latest, progress, error };
        Replay();
    }

    public static string Log(Exception e)
    {
        string message = e switch
        {
            InvalidDataException or TimeoutException => e.Message,
            UnauthorizedAccessException => "Нет доступа на запись. Распакуй Waystone в свою папку.",
            HttpRequestException { StatusCode: HttpStatusCode.NotFound } => "Релиз или файл обновления пока недоступен на GitHub.",
            HttpRequestException { StatusCode: { } code } => $"GitHub ответил HTTP {(int)code}. Попробуй позже.",
            HttpRequestException or OperationCanceledException => "Нет ответа GitHub. Проверь интернет и повтори позже.",
            IOException => "Не удалось записать файлы. Проверь место на диске и закрой другие копии Waystone.",
            JsonException => "GitHub вернул некорректные данные релиза.",
            _ => "Не удалось обновить Waystone. Проверь папку установки и журнал обновления."
        };
        try
        {
            Directory.CreateDirectory(Local);
            File.AppendAllText(Path.Combine(Local, "update.log"), $"{DateTimeOffset.Now:O} {message} {e}\n");
        }
        catch (Exception failure) { System.Diagnostics.Trace.TraceError(failure.Message); }
        return message;
    }

    public void SetAuto(bool value)
    {
        if (Store.Demo) { Report("error", error: DemoError); return; }
        try
        {
            var next = settings with { Auto = value };
            Store.Save(SettingsFile, next);
            settings = next;
        }
        catch (Exception e) { Report("error", error: Log(e)); }
    }

    private static async Task<HttpResponseMessage> GetAsync(string url, CancellationToken token, bool revalidate = false)
    {
        var uri = new Uri(url);
        for (int i = 0; i < 5; i++)
        {
            if (uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort || uri.UserInfo != "" ||
                uri.Host is not ("github.com" or "api.github.com" or "release-assets.githubusercontent.com" or "objects.githubusercontent.com"))
                throw new InvalidDataException("Загрузка отменена: неверный адрес GitHub.");
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.UserAgent.ParseAdd($"Waystone/{VersionText}");
            if (revalidate) request.Headers.CacheControl = new() { NoCache = true };
            var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
            if (response.IsSuccessStatusCode) return response;
            using (response)
            {
                if ((int)response.StatusCode is >= 300 and < 400 && response.Headers.Location is { } location)
                    uri = new Uri(uri, location);
                else response.EnsureSuccessStatusCode();
            }
        }
        throw new InvalidDataException("Слишком много перенаправлений GitHub.");
    }

    private static Version Parse(string? text) => Version.TryParse(text, out var v) && v.Build >= 0 && v.Revision == -1 && v.ToString() == text
        ? v : throw new InvalidDataException("Некорректная версия релиза.");

    public async Task CheckAsync(bool force = false)
    {
        if (Store.Demo) { Report("error", error: DemoError); return; }
        if (busy) return;
        busy = true;
        try
        {
            Report("checking");
            var now = DateTimeOffset.UtcNow;
            // A manual check must never be answered from cache: a 404 before the first
            // release used to stick for six hours and looked like a broken updater.
            var window = settings.Error != null ? TimeSpan.FromMinutes(5) : TimeSpan.FromHours(6);
            if (force || now < settings.Checked || now - settings.Checked >= window)
            {
                settings = new(settings.Auto, now, Error: "Проверка обновлений была прервана.");
                Store.Save(SettingsFile, settings);
                try
                {
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
                    timeout.CancelAfter(TimeSpan.FromSeconds(20));
                    using var response = await GetAsync($"https://api.github.com/repos/{Repo}/releases/latest", timeout.Token, force);
                    using var data = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(timeout.Token));
                    var root = data.RootElement;
                    string tag = root.GetProperty("tag_name").GetString() ?? "";
                    var latest = Parse(tag.StartsWith('v') ? tag[1..] : null);
                    if (latest > Parse(VersionText))
                    {
                        if (!root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array ||
                            !new[] { Zip, Zip + ".sha256" }.All(name => assets.EnumerateArray().Any(a => a.GetProperty("name").GetString() == name)))
                            throw new InvalidDataException("В релизе нет ZIP или контрольной суммы SHA-256.");
                    }
                    settings = new(settings.Auto, now, latest.ToString());
                }
                catch (Exception e) { settings = settings with { Error = Log(e) }; }
                Store.Save(SettingsFile, settings);
            }
            if (settings.Error != null) Report("error", error: settings.Error);
            else Report(Parse(settings.Latest) > Parse(VersionText) ? "available" : "idle");
        }
        catch (Exception e) { Report("error", error: Log(e)); }
        finally { busy = false; }
    }

    internal static string ParseChecksum(string text)
    {
        // GNU sha256sum: digest, space, text/binary marker, exact asset name.
        string line = text.EndsWith("\r\n", StringComparison.Ordinal) ? text[..^2] : text.EndsWith('\n') ? text[..^1] : text;
        if (line.Length != 66 + Zip.Length || line[64] != ' ' || line[65] is not (' ' or '*') ||
            line[66..] != Zip || !line[..64].All(Uri.IsHexDigit))
            throw new InvalidDataException("Некорректная контрольная сумма SHA-256.");
        return line[..64];
    }

    public async Task InstallAsync(Action close)
    {
        if (Store.Demo) { Report("error", error: DemoError); return; }
        if (busy || settings.Latest is not string version) return;
        busy = true;
        try
        {
            if (Parse(version) <= Parse(VersionText)) return;
            UpdateInstaller.ValidateTarget(Store.Root, Work);
            Report("downloading");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
            timeout.CancelAfter(TimeSpan.FromMinutes(10));
            var token = timeout.Token;
            using (new FileStream(Path.Combine(Store.Root, Path.GetRandomFileName()), FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) { }
            Directory.CreateDirectory(Work);
            string url = $"https://github.com/{Repo}/releases/download/v{version}/{Zip}";
            string file = Path.Combine(Work, Zip);
            using var checksum = await GetAsync(url + ".sha256", token);
            string expected = ParseChecksum(await checksum.Content.ReadAsStringAsync(token));
            await File.WriteAllTextAsync(file + ".sha256", expected, token);
            using var response = await GetAsync(url, token);
            long length = response.Content.Headers.ContentLength ?? 0;
            await using var input = await response.Content.ReadAsStreamAsync(token);
            await using (var output = new FileStream(file, FileMode.Create, FileAccess.ReadWrite, FileShare.None, 81920, true))
            {
                byte[] buffer = new byte[81920];
                int percent = 0;
                int n;
                while ((n = await input.ReadAsync(buffer, token)) > 0)
                {
                    await output.WriteAsync(buffer.AsMemory(0, n), token);
                    if (length > 0 && output.Position * 100 / length > percent)
                        Report("downloading", percent = (int)(output.Position * 100 / length));
                }
                if (percent < 100) Report("downloading", 100);
                await Task.Run(() => VerifyAndExtractAsync(output, expected, version, token), token);
            }
            token.ThrowIfCancellationRequested();
            await UpdateInstaller.StartAsync(Path.Combine(Work, version), token);
            Report("ready", 100);
            await Task.Delay(900, lifetime);
            close();
        }
        catch (Exception e) when (!lifetime.IsCancellationRequested) { Report("error", error: Log(e)); }
        catch (Exception) when (lifetime.IsCancellationRequested) { }
        finally { busy = false; }
    }

    internal static async Task VerifyAndExtractAsync(Stream archive, string expected, string version, CancellationToken token)
    {
        string stage = Path.Combine(Work, Parse(version).ToString());
        archive.Position = 0;
        string actual = Convert.ToHexString(await SHA256.HashDataAsync(archive, token));
        if (!actual.Equals(expected, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("SHA-256 не совпадает. Установка отменена.");
        archive.Position = 0;
        if (Directory.Exists(stage)) Directory.Delete(stage, true);
        try { ZipFile.ExtractToDirectory(archive, stage); }
        catch (InvalidDataException ex) { throw new InvalidDataException("Архив повреждён. Установка отменена.", ex); }
        UpdateInstaller.Validate(stage, version);
    }
}
