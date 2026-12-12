"""Windows, Python 3.11+, .NET 10 SDK on PATH. Run python Tests/update_sandbox.py.
Build instrumented copies only; never launch the desktop overlay or use real AppData.
"""
import hashlib
import io
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import time
import uuid
import zipfile

ROOT = Path(__file__).resolve().parents[1]
BASE = 'fb252fa76b7aee60e02fea9bb7fc339e9ac6f3d0'
ZIP = 'Waystone-win-x64.zip'

# Exercise actual Updater/UpdateInstaller with deterministic HTTP and no UI.
PROBE = r'''
using System.Net;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
namespace Sidekick;
internal sealed class Probe : HttpMessageHandler
{
    public static readonly string Root = Environment.GetEnvironmentVariable("QA_ROOT") ?? throw new IOException();
    private static string mode = "idle";
    private static int calls;
    private static void Require(bool ok, string step)
    {
        if (!ok) throw new InvalidDataException(step);
    }
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken token)
    {
        const string zip = "Waystone-win-x64.zip";
        var url = req.RequestUri!.AbsoluteUri;
        var result = new HttpResponseMessage(HttpStatusCode.OK);
        if (url == "https://api.github.com/repos/kettarry/waystone/releases/latest")
        {
            calls++;
            if (Updater.VersionText != "0.3.5") Require(req.Headers.CacheControl?.NoCache == true, "manual revalidation");
            if (mode == "error") result.StatusCode = HttpStatusCode.ServiceUnavailable;
            string tag = mode == "available" ? Next : Updater.VersionText;
            result.Content = new StringContent(JsonSerializer.Serialize(new { tag_name = "v" + tag,
                assets = new[] { new { name = zip }, new { name = zip + ".sha256" } } }));
        }
        else
        {
            string prefix = "https://github.com/kettarry/waystone/releases/download/v0.4.0/" + zip;
            Require(url == prefix || url == prefix + ".sha256", "unexpected download");
            result.Content = new StreamContent(File.OpenRead(Path.Combine(Root, Path.GetFileName(url))));
        }
        return Task.FromResult(result);
    }
    private static string Next => Updater.VersionText == "0.3.5" ? "0.4.0" : "0.4.1";
    private static async Task RejectBadArchives()
    {
        foreach (var name in new[] { "wrong-hash", "incomplete", "../escaped" })
        {
            using var stream = new MemoryStream();
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true)) zip.CreateEntry(name);
            var hash = name == "wrong-hash" ? new string('0', 64) : Convert.ToHexString(SHA256.HashData(stream.ToArray()));
            try
            {
                await Updater.VerifyAndExtractAsync(stream, hash, Next, CancellationToken.None);
                throw new InvalidOperationException("Accepted bad archive");
            }
            catch (InvalidDataException) { }
            catch (IOException) when (name == "../escaped") { }
            Require(!File.Exists(Path.Combine(Updater.Work, "escaped")), "archive traversal");
            if (name == "wrong-hash") Require(!Directory.Exists(Path.Combine(Updater.Work, Next)), "extracted before digest");
        }
    }
    internal static async Task Run(Campaign campaign, string[] args)
    {
        try
        {
            string state = Path.Combine(Store.Folder, "state.json");
            if (args is ["--updated", _])
            {
                Require(Updater.VersionText == "0.4.0" && !Directory.Exists(Updater.Work), "restart/cleanup");
                Require(File.ReadAllBytes(state).SequenceEqual(File.ReadAllBytes(Path.Combine(Root, "before"))), "state changed");
                File.WriteAllText(Path.Combine(Root, "done"), Environment.ProcessPath!);
                return;
            }
            Store.Save("updates.json", new { auto = false, @checked = DateTimeOffset.UtcNow, error = "cached" });
            var events = new List<JsonElement>();
            var u = new Updater(o => events.Add(JsonSerializer.SerializeToElement(o)), CancellationToken.None);
            string Last() => events[^1].GetProperty("state").GetString()!;
            await u.CheckAsync();
            Require(calls == 0 && Last() == "error", "startup cache");
            foreach (string expected in new[] { "idle", "error", "available" })
            {
                mode = expected;
                int before = calls;
                events.Clear();
                await u.CheckAsync(force: true);
                Require(calls == before + 1 && events[0].GetProperty("state").GetString() == "checking" && Last() == expected, expected);
                if (expected == "error") Require(!string.IsNullOrEmpty(events[^1].GetProperty("error").GetString()), "empty failure");
                if (expected == "available") Require(events[^1].GetProperty("version").GetString() == Next, "wrong version");
                var last = events[^1].GetRawText();
                u.Replay();
                Require(last == events[^1].GetRawText(), "replay");
            }
            if (Updater.VersionText != "0.3.5") { await RejectBadArchives(); return; }
            campaign.SetBuild(Progress.Builtin);
            campaign.Check("rw.king", true);
            campaign.SetLevel(39);
            File.Copy(state, Path.Combine(Root, "before"));
            bool closed = false;
            await u.InstallAsync(() => closed = true);
            var progress = events.Where(e => e.GetProperty("state").GetString() == "downloading")
                .Select(e => e.GetProperty("progress").GetInt32()).ToArray();
            Require(closed && Last() == "ready" && progress.First() == 0 && progress.Last() == 100 && progress.SequenceEqual(progress.Order()), "install/progress");
        }
        catch (Exception ex) { File.WriteAllText(Path.Combine(Root, "failure"), ex.ToString()); Environment.ExitCode = 1; }
        finally { Application.ExitThread(); }
    }
}
'''


def build(root, old, mutex):
    src = root / ('baseline' if old else 'candidate')
    out = root / ('installed copy' if old else 'candidate publish')
    if old:
        with zipfile.ZipFile(io.BytesIO(baseline)) as archive:
            archive.extractall(src)
    else:
        shutil.copytree(ROOT / 'App', src / 'App', ignore=shutil.ignore_patterns('bin', 'obj', 'config.json'))
        shutil.copy(ROOT / 'Directory.Build.targets', src)
    app = src / 'App'

    def swap(file, before, after):
        path = app / file
        text = path.read_text(encoding='utf-8')
        if text.count(before) != 1:
            raise RuntimeError(f'Unexpected seam: {file}: {before}')
        path.write_text(text.replace(before, after), encoding='utf-8')

    for file, folder in [('Store.cs', 'ApplicationData'), ('Updater.cs', 'LocalApplicationData')]:
        swap(file, f'Environment.GetFolderPath(Environment.SpecialFolder.{folder})', f'Path.Combine(Probe.Root, "{folder}")')
    swap('Updater.cs', 'new HttpClientHandler { AllowAutoRedirect = false }', 'new Probe()')
    swap('UpdateInstaller.cs', 'Waystone.Native"', mutex + '"')
    if old:
        swap('Program.cs', 'Waystone.Native"', mutex + '"')
        swap('Program.cs', 'Waystone.Native.Show', mutex + '.Show')
    else:
        swap('Program.cs', '{Store.AppName}.Native', mutex)
    swap('Program.cs', 'using var window = new Overlay(campaign);', '''if (Environment.GetEnvironmentVariable("QA_ROOT") != null)
        {
            async void Start(object? sender, EventArgs e) { Application.Idle -= Start; await Probe.Run(campaign, args); }
            Application.Idle += Start;
            Application.Run();
            mutex.ReleaseMutex();
            return;
        }
        using var window = new Overlay(campaign);''')
    swap('UpdateInstaller.cs', 'MessageBox.Show(Updater.Log(ex), "Waystone", MessageBoxButtons.OK, MessageBoxIcon.Error);',
         'File.WriteAllText(Path.Combine(Probe.Root, "failure"), ex.ToString());')
    (app / 'Probe.cs').write_text(PROBE, encoding='utf-8')
    subprocess.run(['dotnet', 'publish', 'App', '-c', 'Release', '-r', 'win-x64', '--self-contained', 'true',
                    '-p:Version=' + ('0.3.5' if old else '0.4.0'), '-o', out], cwd=src, check=True)
    return out


def run(root):
    mutex = 'Waystone.QA.' + uuid.uuid4().hex
    env = dict(os.environ, QA_ROOT=str(root), POE2_LOG=str(root / 'empty.log'))
    failure = root / 'failure'
    for old in (False, True):
        folder = build(root, old, mutex)
        exe = folder / 'Waystone.exe'
        result = subprocess.run([exe], cwd=folder, env=env, timeout=90)
        if failure.exists():
            raise RuntimeError(failure.read_text(encoding='utf-8'))
        result.check_returncode()
        print(('0.3.5' if old else 'candidate') + ': cached startup, forced idle/error/available, replay OK', flush=True)
        if not old:
            print('candidate: wrong hash, incomplete archive and traversal rejected', flush=True)
            shutil.make_archive(str(root / ZIP[:-4]), 'zip', folder)
            with (root / ZIP).open('rb') as stream:
                digest = hashlib.file_digest(stream, 'sha256').hexdigest()
            (root / (ZIP + '.sha256')).write_bytes(f'{digest}  {ZIP}\n'.encode())
    for _ in range(600):
        if failure.exists():
            raise RuntimeError(failure.read_text(encoding='utf-8'))
        done = root / 'done'
        if done.exists() and done.read_text(encoding='utf-8') == str(exe):
            print('0.3.5 -> 0.4.0: progress 0..100, helper, replacement, installed exe restart, cleanup, identical state OK')
            return
        time.sleep(0.1)
    raise TimeoutError('No restart receipt')


if __name__ == '__main__':
    # Bundled Git may be callable only by the parent shell. Accept a git archive pipe there.
    baseline = sys.stdin.buffer.read() if sys.argv[1:] == ['--stdin'] else subprocess.check_output(
        ['git', 'archive', '--format=zip', BASE, 'App', 'Directory.Build.targets'], cwd=ROOT)
    with zipfile.ZipFile(io.BytesIO(baseline)) as source:
        if source.comment != BASE.encode():
            raise RuntimeError('Expected v0.3.5 git archive')
    with tempfile.TemporaryDirectory(prefix='Waystone QA ', dir=os.environ.get('TMPDIR')) as tmp:
        run(Path(tmp).resolve())
