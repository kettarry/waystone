namespace Sidekick;

internal sealed class PassiveCache(string root, HttpMessageHandler? transport)
{
    private readonly string directory = Path.Combine(root, "passives");
    internal string Graph => Path.Combine(directory, PassiveGraph.Digest + ".graph");
    private string Preference(Guid import) => Path.Combine(directory, $"{import:N}.slot");

    private static void RejectLink(string path)
    {
        try
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new IOException();
        }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }
    }

    internal void CheckPaths()
    {
        if (!Path.IsPathFullyQualified(root)) throw new IOException();
        RejectLink(root);
        RejectLink(directory);
        RejectLink(Graph);
    }

    internal int? LastSlot(Guid import)
    {
        var path = Preference(import);
        RejectLink(path);
        try
        {
            using var input = File.OpenRead(path);
            int slot = input.ReadByte();
            if (slot is < 1 or > 16 || input.ReadByte() != -1) throw new IOException();
            return slot;
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    internal void Remember(Guid import, int slot, CancellationToken token) =>
        Publish(Preference(import), [checked((byte)slot)], token);

    private void Publish(string path, byte[] bytes, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        CheckPaths();
        RejectLink(path);
        Directory.CreateDirectory(directory);
        var temp = Path.Combine(directory, $"{Guid.NewGuid():N}.tmp");
        try
        {
            using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                output.Write(bytes);
                output.Flush(true);
            }
            token.ThrowIfCancellationRequested();
            File.Move(temp, path, true);
        }
        finally { File.Delete(temp); }
    }

    internal async Task DownloadAsync(CancellationToken token)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(30));
        using var http = new HttpClient(transport ?? new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false },
            disposeHandler: transport == null);
        using var response = await http.GetAsync(PassiveGraph.Source, HttpCompletionOption.ResponseHeadersRead, limit.Token);
        if (response.StatusCode != System.Net.HttpStatusCode.OK) throw new HttpRequestException();
        if (response.Content.Headers.ContentLength is long length && length != PassiveGraph.Size) throw new InvalidDataException();
        await using var stream = await response.Content.ReadAsStreamAsync(limit.Token);
        byte[] bytes = new byte[PassiveGraph.Size];
        try
        {
            await stream.ReadExactlyAsync(bytes, limit.Token);
            if (await stream.ReadAsync(new byte[1], limit.Token) != 0) throw new InvalidDataException();
        }
        catch (EndOfStreamException) { throw new InvalidDataException(); }
        catch (IOException ex) { throw new HttpRequestException(null, ex); }
        PassiveGraph.Verify(bytes);
        Publish(Graph, bytes, limit.Token);
    }
}
