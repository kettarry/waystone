"""Windows, Python 3.11+, .NET 10 SDK on PATH. Run python Tests/update_sandbox.py.
Optional --zip PATH verifies and replaces files without launching that package.
Build instrumented copies only; never launch the desktop overlay or use real AppData.
"""
import argparse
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
BASE = '71c8bfe11bca8c090c75381e2b39d539d242a5a2'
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
            Require(req.Headers.CacheControl?.NoCache == true, "manual revalidation");
            if (mode == "error") result.StatusCode = HttpStatusCode.ServiceUnavailable;
            string tag = mode == "available" ? Next : Updater.VersionText;
            result.Content = new StringContent(JsonSerializer.Serialize(new { tag_name = "v" + tag,
                assets = new[] { new { name = zip }, new { name = zip + ".sha256" } } }));
        }
        else
        {
            string prefix = "https://github.com/kettarry/waystone/releases/download/v0.5.0/" + zip;
            Require(url == prefix || url == prefix + ".sha256", "unexpected download");
            result.Content = new StreamContent(File.OpenRead(Path.Combine(Root, Path.GetFileName(url))));
        }
        return Task.FromResult(result);
    }
    private static string Next => Updater.VersionText == "0.4.0" ? "0.5.0" : "0.5.1";
    private static async Task RejectBadArchives()
    {
        foreach (var name in new[] { "wrong-hash", "corrupt", "incomplete", "../escaped" })
        {
            using var stream = new MemoryStream();
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true)) zip.CreateEntry(name);
            if (name == "corrupt") stream.SetLength(7);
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
            if (args is ["--verify", var digest])
            {
                using var package = File.OpenRead(Path.Combine(Root, "package.zip"));
                await Updater.VerifyAndExtractAsync(package, digest, Next, CancellationToken.None);
                return;
            }
            if (args is ["--replace"])
            {
                UpdateInstaller.ReplaceFiles(Path.Combine(Root, "package target"));
                return;
            }
            if (args is ["--updated", _])
            {
                Require(Updater.VersionText == "0.5.0" && !Directory.Exists(Updater.Work), "restart/cleanup");
                Require(campaign.ActiveBuild == Progress.Builtin && campaign.LevelManual && campaign.Level == 39 &&
                    campaign.Checks["rw.king"] && campaign.Checks["a1.sniper"], "loaded progress");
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
            Require(Updater.VersionText == args.Single(), "unexpected project version");
            await RejectBadArchives();
            if (Updater.VersionText == "0.5.0") return;
            campaign.SetBuild(Progress.Builtin);
            campaign.Check("rw.king", true);
            campaign.Check("a1.sniper", true);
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
    swap('UpdateInstaller.cs', 'Waystone.Update.', mutex + '.Update.')
    swap('UpdateInstaller.cs', 'private static void ReplaceFiles', 'internal static void ReplaceFiles')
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
    subprocess.run([os.environ.get('DOTNET_EXE', 'dotnet'), 'publish', 'App', '-c', 'Release', '-r', 'win-x64',
                    '--self-contained', 'true', '-o', out], cwd=src, check=True)
    return out


def sha256(path):
    with path.open('rb') as stream:
        return hashlib.file_digest(stream, 'sha256').hexdigest()


def run(root, package):
    mutex = 'Waystone.QA.' + uuid.uuid4().hex
    env = dict(os.environ, QA_ROOT=str(root), POE2_LOG=str(root / 'empty.log'), POE2_SIDEKICK_DEMO='0')
    failure = root / 'failure'

    def probe(folder, *args):
        result = subprocess.run([folder / 'Waystone.exe', *args], cwd=folder, env=env, timeout=90)
        if failure.exists():
            raise RuntimeError(failure.read_text(encoding='utf-8'))
        result.check_returncode()

    candidate = build(root, False, mutex)
    installed = build(root, True, mutex)
    probe(candidate, '0.5.0')
    if package:
        target = shutil.copytree(installed, root / 'package target')
        archive = shutil.copyfile(package, root / 'package.zip')
        digest = sha256(archive)
        probe(installed, '--verify', digest)
        probe(candidate, '--replace')
        with zipfile.ZipFile(archive) as z:
            files = [entry for entry in z.infolist() if not entry.is_dir()]
            for entry in files:
                if sha256(target / entry.filename) != hashlib.sha256(z.read(entry)).hexdigest():
                    raise RuntimeError(f'Replacement mismatch: {entry.filename}')
        print(f'ZIP {digest}: v0.4.0 verification, {len(files)} replaced files match', flush=True)
        shutil.rmtree(root / 'LocalApplicationData' / 'Waystone' / 'update' / '0.5.0')
    shutil.make_archive(str(root / ZIP[:-4]), 'zip', candidate)
    (root / (ZIP + '.sha256')).write_bytes(f'{sha256(root / ZIP)}  {ZIP}\n'.encode())
    probe(installed, '0.4.0')
    print('Both versions: cached startup, forced idle/error/available, replay OK', flush=True)
    print('Both versions: wrong hash, corrupt, incomplete and traversal rejected', flush=True)
    exe = installed / 'Waystone.exe'
    for _ in range(600):
        if failure.exists():
            raise RuntimeError(failure.read_text(encoding='utf-8'))
        done = root / 'done'
        if done.exists() and done.read_text(encoding='utf-8') == str(exe):
            print('0.4.0 -> 0.5.0: progress 0..100, helper, replacement, installed exe restart, cleanup, identical state and loaded marks OK')
            return
        time.sleep(0.1)
    raise TimeoutError('No restart receipt')


if __name__ == '__main__':
    # Bundled Git may be callable only by the parent shell. Accept a git archive pipe there.
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--stdin', action='store_true')
    parser.add_argument('--zip', type=Path)
    args = parser.parse_args()
    baseline = sys.stdin.buffer.read() if args.stdin else subprocess.check_output(
        ['git', 'archive', '--format=zip', BASE, 'App', 'Directory.Build.targets'], cwd=ROOT)
    with zipfile.ZipFile(io.BytesIO(baseline)) as source:
        if source.comment != BASE.encode():
            raise RuntimeError('Expected v0.4.0 git archive')
    with tempfile.TemporaryDirectory(prefix='Waystone QA ', dir=os.environ.get('TMPDIR')) as tmp:
        run(Path(tmp).resolve(), args.zip)
