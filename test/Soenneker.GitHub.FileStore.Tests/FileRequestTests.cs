using System;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Kiota.Abstractions;

namespace Soenneker.GitHub.FileStore.Tests;

public sealed class FileRequestTests
{
    private const string FileBody = """
        {"type":"file","sha":"src","name":"source","content":"YWJj\nZA==","encoding":"base64","path":"source","size":4,
         "url":"https://example.invalid/file","html_url":"https://example.invalid/file","git_url":"https://example.invalid/file",
         "download_url":"https://example.invalid/file","_links":{"self":"x","git":"x","html":"x"}}
        """;

    [Test]
    public async Task Move_deletes_only_the_copied_revision(CancellationToken cancellationToken)
    {
        var reads = 0;
        using var client = new LocalGitHubClient(request =>
        {
            if (request.Method == HttpMethod.Get)
            {
                if (request.RequestUri!.AbsolutePath.EndsWith("/source", StringComparison.Ordinal))
                    reads++;

                return (HttpStatusCode.OK, FileBody);
            }

            using JsonDocument body = JsonDocument.Parse(request.Content!.ReadAsStream());
            if (request.Method == HttpMethod.Put && body.RootElement.GetProperty("content").GetString() == "YWJjZA==")
                return (HttpStatusCode.OK, """{"commit":{"sha":"done"}}""");

            if (request.Method == HttpMethod.Delete && body.RootElement.GetProperty("sha").GetString() == "src")
                return (HttpStatusCode.Conflict, """{"message":"changed"}""");

            throw new InvalidOperationException("Unexpected write.");
        });
        var store = new GitHubFileStore(client, null!, NullLogger<GitHubFileStore>.Instance);
        try
        {
            await store.Move("owner", "repo", "source", "dest", "move", cancellationToken: cancellationToken);
        }
        catch (ApiException ex) when (ex.ResponseStatusCode == 409 && reads == 1 && client.Calls == 4)
        {
            return;
        }

        throw new InvalidOperationException("Expected a conflict with no source reread.");
    }

    [Test]
    public async Task Read_decodes_wrapped_base64(CancellationToken cancellationToken)
    {
        using var client = new LocalGitHubClient(_ => (HttpStatusCode.OK, FileBody));
        var store = new GitHubFileStore(client, null!, NullLogger<GitHubFileStore>.Instance);
        if (await store.Read("owner", "repo", "source", cancellationToken) != "abcd")
            throw new InvalidOperationException("Unexpected text.");
    }
}
