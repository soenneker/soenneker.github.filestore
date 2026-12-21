using System.Buffers;
using System.Buffers.Text;
using System.Text;
using Microsoft.Kiota.Abstractions;
using Soenneker.GitHub.OpenApiClient.Repos.Item.Item.Contents.Item;
using Microsoft.Extensions.Logging;
using Microsoft.Kiota.Abstractions.Serialization;
using Soenneker.Extensions.String;
using Soenneker.Extensions.Task;
using Soenneker.Extensions.ValueTask;
using Soenneker.GitHub.ClientUtil.Abstract;
using Soenneker.GitHub.FileStore.Abstract;
using Soenneker.GitHub.OpenApiClient;
using Soenneker.GitHub.OpenApiClient.Models;
using Soenneker.Utils.File.Abstract;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Soenneker.GitHub.FileStore;

public sealed class GitHubFileStore : IGitHubFileStore
{
    private readonly IGitHubOpenApiClientUtil _clientUtil;
    private readonly IFileUtil _fileUtil;
    private readonly ILogger<GitHubFileStore> _logger;

    public GitHubFileStore(IGitHubOpenApiClientUtil clientUtil, IFileUtil fileUtil, ILogger<GitHubFileStore> logger)
    {
        _clientUtil = clientUtil;
        _fileUtil = fileUtil;
        _logger = logger;
    }

    public ValueTask<ContentFile> Get(string owner, string repo, string path, CancellationToken cancellationToken = default)
    {
        return Get(owner, repo, path, null, cancellationToken);
    }

    private async ValueTask<ContentFile> Get(string owner, string repo, string path, string? branch, CancellationToken cancellationToken)
    {
        path = path.TrimStart('/');
        GitHubFileStoreLog.Get(_logger, path, owner, repo, null);

        GitHubOpenApiClient client;
        try
        {
            client = await _clientUtil.Get(cancellationToken)
                                      .NoSync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to acquire GitHub client for Get('{Path}').", path);
            throw;
        }

        return (await GetContent(client.Repos[owner][repo].Contents[path], path, branch, true, cancellationToken).NoSync())!;
    }

    private static Action<RequestConfiguration<WithPathItemRequestBuilder.WithPathItemRequestBuilderGetQueryParameters>>
        SelectBranch(string branch) => config => config.QueryParameters.Ref = branch;

    private async ValueTask<ContentFile?> GetContent(WithPathItemRequestBuilder endpoint, string path, string? branch, bool required,
        CancellationToken cancellationToken)
    {
        ReposGetContent200Response? response;
        try
        {
            response = await endpoint.GetAsync(branch is null ? null : SelectBranch(branch), cancellationToken).NoSync();
        }
        catch (BasicError ex) when (ex.ResponseStatusCode == 404)
        {
            if (!required)
                return null;

            throw new FileNotFoundException($"File not found: {path}", ex);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error retrieving content for '{Path}'.", path);
            throw;
        }

        if (response?.ContentFile == null)
        {
            if (!required)
                return null;

            var message = $"File not found: {path}";
            _logger.LogWarning(message);
            throw new FileNotFoundException(message);
        }

        if (_logger.IsEnabled(LogLevel.Debug))
            GitHubFileStoreLog.Retrieved(_logger, path, response.ContentFile.Sha, null);
        return response.ContentFile;
    }

    public async ValueTask<string> Read(string owner, string repo, string path, CancellationToken cancellationToken = default)
    {
        path = path.TrimStart('/');
        GitHubFileStoreLog.ReadBytes(_logger, path, owner, repo, null);

        try
        {
            ContentFile file = await Get(owner, repo, path, cancellationToken).NoSync();
            string content = RequireContent(file, path);
            if (!IsBase64(file))
                return content;

            return DecodeBase64(content, path, reencode: false);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to read file '{Path}' to bytes.", path);
            throw;
        }
    }

    private string DecodeBase64(string content, string path, bool reencode)
    {
        int capacity = content.Length / 4 * 3;
        byte[]? rented = null;
        Span<byte> decoded = capacity <= 1024 ? stackalloc byte[capacity] : (rented = ArrayPool<byte>.Shared.Rent(capacity));
        try
        {
            if (!Convert.TryFromBase64String(content, decoded, out int written))
                throw new FormatException("The file content is not valid Base64.");

            if (_logger.IsEnabled(LogLevel.Debug))
                GitHubFileStoreLog.BytesRead(_logger, written, path, null);
            return reencode ? Convert.ToBase64String(decoded[..written]) : Encoding.UTF8.GetString(decoded[..written]);
        }
        finally
        {
            if (rented != null)
            {
                decoded[..capacity].Clear();
                ArrayPool<byte>.Shared.Return(rented);
            }
        }
    }

    private static bool IsBase64(ContentFile file) => string.Equals(file.Encoding, "base64", StringComparison.OrdinalIgnoreCase);

    private string RequireContent(ContentFile file, string path)
    {
        if (file.Content is { } content)
            return content;

        var message = $"File not found: {path}";
        _logger.LogWarning(message);
        throw new FileNotFoundException(message);
    }

    public async ValueTask<byte[]> ReadToBytes(string owner, string repo, string path, CancellationToken cancellationToken = default)
    {
        path = path.TrimStart('/');
        GitHubFileStoreLog.ReadText(_logger, path, owner, repo, null);

        ContentFile contentFile;
        try
        {
            contentFile = await Get(owner, repo, path, cancellationToken)
                .NoSync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get content for '{Path}'.", path);
            throw;
        }

        string content = RequireContent(contentFile, path);
        byte[] data;
        if (IsBase64(contentFile))
        {
            data = content.ToBytesFromBase64();
            if (_logger.IsEnabled(LogLevel.Debug))
                GitHubFileStoreLog.Decoded(_logger, path, data.Length, null);
        }
        else
        {
            data = content.ToBytes();
            if (_logger.IsEnabled(LogLevel.Debug))
                GitHubFileStoreLog.Converted(_logger, path, data.Length, null);
        }

        return data;
    }

    public async ValueTask ReadToFile(string owner, string repo, string path, string filePath, CancellationToken cancellationToken = default)
    {
        path = path.TrimStart('/');
        GitHubFileStoreLog.Download(_logger, path, owner, repo, filePath, null);

        byte[] fileBytes;
        try
        {
            fileBytes = await ReadToBytes(owner, repo, path, cancellationToken)
                .NoSync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to read '{Path}' to bytes for writing to file.", path);
            throw;
        }

        try
        {
            await _fileUtil.Write(filePath, fileBytes, true, cancellationToken)
                           .NoSync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to write bytes to local file '{FilePath}'.", filePath);
            throw;
        }

        if (_logger.IsEnabled(LogLevel.Debug))
            GitHubFileStoreLog.Downloaded(_logger, path, filePath, null);
    }

    public async ValueTask<FileCommit?> Write(string owner, string repo, string path, string content, string? message = null, string branch = "main",
        string? authorName = null, string? authorEmail = null, CancellationToken cancellationToken = default)
    {
        path = path.TrimStart('/');
        GitHubFileStoreLog.WriteText(_logger, path, owner, repo, branch, null);

        return await WriteCore(owner, repo, path, null, (content ?? string.Empty).ToBase64(), message, branch, authorName, authorEmail, cancellationToken)
            .NoSync();
    }

    public async ValueTask<FileCommit?> WriteFromFile(string owner, string repo, string path, string filePath, string? message = null, string branch = "main",
        string? authorName = null, string? authorEmail = null, CancellationToken cancellationToken = default)
    {
        path = path.TrimStart('/');
        GitHubFileStoreLog.Upload(_logger, filePath, path, owner, repo, branch, null);

        byte[] fileBytes;
        try
        {
            fileBytes = await _fileUtil.ReadToBytes(filePath, true, cancellationToken)
                                       .NoSync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to read local file '{LocalFilePath}'.", filePath);
            throw;
        }

        return await WriteBytes(owner, repo, path, fileBytes, message, branch, authorName, authorEmail, cancellationToken)
            .NoSync();
    }

    public ValueTask<FileCommit?> WriteBytes(string owner, string repo, string path, byte[] content, string? message = null, string branch = "main",
        string? authorName = null, string? authorEmail = null, CancellationToken cancellationToken = default) =>
        WriteCore(owner, repo, path, content, null, message, branch, authorName, authorEmail, cancellationToken);

    private async ValueTask<FileCommit?> WriteCore(string owner, string repo, string path, byte[]? bytes, string? base64, string? message,
        string branch, string? authorName, string? authorEmail, CancellationToken cancellationToken)
    {
        path = path.TrimStart('/');
        GitHubFileStoreLog.WriteBytes(_logger, path, owner, repo, branch, null);

        GitHubOpenApiClient client;
        try
        {
            client = await _clientUtil.Get(cancellationToken)
                                      .NoSync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to acquire GitHub client for WriteBytes('{Path}').", path);
            throw;
        }

        var requestBody = new ReposCreateOrUpdateFileContentsRequest
        {
            Message = message ?? GetDefaultMessage("Write", path),
            Content = base64 ?? Convert.ToBase64String(bytes!),
            Branch = branch,
            Author = authorName != null && authorEmail != null
                ? new ReposCreateOrUpdateFileContentsRequestAuthor
                {
                    Name = authorName,
                    Email = authorEmail
                }
                : null
        };

        var endpoint = client.Repos[owner][repo].Contents[path];
        ContentFile? existing = await GetContent(endpoint, path, branch, false, cancellationToken).NoSync();
        if (existing != null)
        {
            requestBody.Sha = existing.Sha;
            if (_logger.IsEnabled(LogLevel.Debug))
                GitHubFileStoreLog.Existing(_logger, path, existing.Sha, null);
        }
        else
        {
            if (_logger.IsEnabled(LogLevel.Debug))
                GitHubFileStoreLog.Missing(_logger, path, null);
        }

        FileCommit? commit;
        try
        {
            commit = await endpoint.PutAsync(requestBody, cancellationToken: cancellationToken)
                                 .NoSync();
        }
        catch (Exception ex) when (!(ex is BasicError))
        {
            _logger.LogError(ex, "Failed to write bytes to '{Path}'.", path);
            throw;
        }

        if (commit != null)
        {
            if (_logger.IsEnabled(LogLevel.Debug))
                GitHubFileStoreLog.Written(_logger, path, commit.Commit?.Sha, null);
        }
        else
        {
            _logger.LogWarning("Write to '{Path}' returned no commit.", path);
        }

        return commit;
    }

    public async ValueTask<IReadOnlyList<FileCommit>> WriteDirectory(string owner, string repo, string rootPath, string localDirPath, string? message = null,
        string branch = "main", string? authorName = null, string? authorEmail = null, CancellationToken cancellationToken = default)
    {
        rootPath = rootPath.TrimStart('/');
        GitHubFileStoreLog.WriteDirectory(_logger, localDirPath, rootPath, owner, repo, branch, null);

        IEnumerable<string> filePaths;
        try
        {
            filePaths = Directory.EnumerateFiles(localDirPath, "*", SearchOption.AllDirectories);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to enumerate files in local directory '{LocalDirectory}'.", localDirPath);
            throw;
        }

        var commits = new List<FileCommit>();
        string prefix = rootPath.TrimEnd('/') + "/";

        foreach (string filePath in filePaths)
        {
            string relativePath = Path.GetRelativePath(localDirPath, filePath)
                                      .Replace('\\', '/');
            string gitHubPath = prefix + relativePath;

            if (_logger.IsEnabled(LogLevel.Debug))
                GitHubFileStoreLog.ProcessFile(_logger, filePath, gitHubPath, null);

            byte[] content;
            try
            {
                content = await _fileUtil.ReadToBytes(filePath, true, cancellationToken)
                                         .NoSync();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to read local file '{LocalFilePath}'. Skipping.", filePath);
                continue;
            }

            try
            {
                FileCommit? commit = await WriteBytes(owner, repo, gitHubPath, content, message, branch, authorName, authorEmail, cancellationToken)
                    .NoSync();
                if (commit != null)
                {
                    commits.Add(commit);
                    if (_logger.IsEnabled(LogLevel.Debug))
                        GitHubFileStoreLog.FileWritten(_logger, gitHubPath, commit.Commit?.Sha, null);
                }
            }
            catch (Exception ex) when (!(ex is BasicError))
            {
                _logger.LogError(ex, "Failed to write file '{GitHubPath}'. Skipping.", gitHubPath);
                continue;
            }
        }

        GitHubFileStoreLog.DirectoryWritten(_logger, commits.Count, null);
        return commits;
    }

    public ValueTask<FileCommit?> Delete(string owner, string repo, string path, string? message = null, string branch = "main",
        string? authorName = null, string? authorEmail = null, CancellationToken cancellationToken = default) =>
        DeleteCore(owner, repo, path, message, branch, authorName, authorEmail, null, cancellationToken);

    private async ValueTask<FileCommit?> DeleteCore(string owner, string repo, string path, string? message, string branch,
        string? authorName, string? authorEmail, string? sourceSha, CancellationToken cancellationToken)
    {
        path = path.TrimStart('/');
        GitHubFileStoreLog.Delete(_logger, path, owner, repo, branch, null);

        GitHubOpenApiClient client;
        try
        {
            client = await _clientUtil.Get(cancellationToken)
                                      .NoSync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to acquire GitHub client for Delete('{Path}').", path);
            throw;
        }

        var endpoint = client.Repos[owner][repo].Contents[path];
        if (sourceSha == null)
        {
            ContentFile? file = await GetContent(endpoint, path, branch, true, cancellationToken).NoSync();
            sourceSha = file!.Sha;
        }

        var requestBody = new ReposDeleteFileRequest
        {
            Message = message ?? GetDefaultMessage("Delete", path),
            Sha = sourceSha,
            Branch = branch,
            Author = authorName != null && authorEmail != null
                ? new ReposDeleteFileRequestAuthor
                {
                    Name = authorName,
                    Email = authorEmail
                }
                : null
        };

        FileCommit? commit;
        try
        {
            commit = await endpoint.DeleteAsync(requestBody, cancellationToken: cancellationToken)
                                 .NoSync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to delete '{Path}'.", path);
            throw;
        }

        if (commit != null)
        {
            if (_logger.IsEnabled(LogLevel.Debug))
                GitHubFileStoreLog.Deleted(_logger, path, commit.Commit?.Sha, null);
        }
        else
        {
            _logger.LogWarning("Delete operation for '{Path}' returned no commit.", path);
        }

        return commit;
    }

    public async ValueTask<ContentFile[]> List(string owner, string repo, string path, CancellationToken cancellationToken = default)
    {
        List<ContentDirectoryItem> directoryItems = await ListItems(owner, repo, path, null, cancellationToken).NoSync();

        if (directoryItems.Count == 0)
            return [];

        var files = new ContentFile[directoryItems.Count];
        for (int i = 0; i < files.Length; i++)
        {
            ContentDirectoryItem item = directoryItems[i];
            files[i] = new ContentFile
            {
                Name = GetDirectoryItemValue(item, "name") as string,
                Path = GetDirectoryItemValue(item, "path") as string,
                Sha = GetDirectoryItemValue(item, "sha") as string,
                Size = GetDirectoryItemValue(item, "size") is { } size ? Convert.ToInt32(size) : null,
                Type = FileType.File,
                Url = GetDirectoryItemValue(item, "url") as string
            };
        }

        return files;
    }

    private async ValueTask<List<ContentDirectoryItem>> ListItems(string owner, string repo, string path, string? branch,
        CancellationToken cancellationToken)
    {
        path = path.TrimStart('/');
        GitHubFileStoreLog.List(_logger, path, owner, repo, null);

        GitHubOpenApiClient client;
        try
        {
            client = await _clientUtil.Get(cancellationToken)
                                      .NoSync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to acquire GitHub client for List('{Path}').", path);
            throw;
        }

        ReposGetContent200Response? response;
        try
        {
            response = await client.Repos[owner][repo]
                                   .Contents[path]
                                   .GetAsync(requestConfiguration: branch is null ? null : SelectBranch(branch),
                                       cancellationToken: cancellationToken)
                                   .NoSync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error retrieving directory contents for '{Path}'.", path);
            throw;
        }

        if (response?.ContentDirectoryItem == null)
        {
            var message = $"Path is not a directory: {path}";
            _logger.LogWarning(message);
            throw new InvalidOperationException(message);
        }

        List<ContentDirectoryItem> items = response.ContentDirectoryItem;

        if (_logger.IsEnabled(LogLevel.Debug))
            GitHubFileStoreLog.Listed(_logger, items.Count, path, null);
        return items;
    }

    public async ValueTask<bool> Exists(string owner, string repo, string path, CancellationToken cancellationToken = default)
    {
        path = path.TrimStart('/');
        GitHubFileStoreLog.CheckExists(_logger, path, owner, repo, null);

        try
        {
            GitHubOpenApiClient client = await _clientUtil.Get(cancellationToken).NoSync();
            if (await GetContent(client.Repos[owner][repo].Contents[path], path, null, false, cancellationToken).NoSync() is null)
            {
                if (_logger.IsEnabled(LogLevel.Debug))
                    GitHubFileStoreLog.DoesNotExist(_logger, path, owner, repo, null);
                return false;
            }

            if (_logger.IsEnabled(LogLevel.Debug))
                GitHubFileStoreLog.Exists(_logger, path, owner, repo, null);
            return true;
        }
        catch (FileNotFoundException)
        {
            if (_logger.IsEnabled(LogLevel.Debug))
                GitHubFileStoreLog.DoesNotExist(_logger, path, owner, repo, null);
            return false;
        }
    }

    public async ValueTask<FileCommit?> Copy(string owner, string repo, string sourcePath, string destPath, string? message = null, string branch = "main",
        string? authorName = null, string? authorEmail = null, CancellationToken cancellationToken = default)
    {
        var result = await CopyCore(owner, repo, sourcePath, destPath, message, branch, authorName, authorEmail, cancellationToken).NoSync();
        return result.Commit;
    }

    private async ValueTask<(FileCommit? Commit, string? SourceSha)> CopyCore(string owner, string repo, string sourcePath, string destPath,
        string? message, string branch, string? authorName, string? authorEmail, CancellationToken cancellationToken)
    {
        sourcePath = sourcePath.TrimStart('/');
        destPath = destPath.TrimStart('/');
        GitHubFileStoreLog.Copy(_logger, sourcePath, destPath, owner, repo, null);

        string encoded;
        string? sourceSha;
        try
        {
            ContentFile source = await Get(owner, repo, sourcePath, branch, cancellationToken).NoSync();
            sourceSha = source.Sha;
            string content = RequireContent(source, sourcePath);
            encoded = IsBase64(source) ? NormalizeBase64(content, sourcePath) : content.ToBase64();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to read source file '{SourcePath}'. Copy aborted.", sourcePath);
            throw;
        }

        try
        {
            FileCommit? commit = await WriteCore(owner, repo, destPath, null, encoded, message, branch, authorName, authorEmail, cancellationToken)
                .NoSync();
            if (_logger.IsEnabled(LogLevel.Debug))
                GitHubFileStoreLog.Copied(_logger, sourcePath, destPath, commit?.Commit?.Sha, null);
            return (commit, sourceSha);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to write copied content to '{DestPath}'.", destPath);
            throw;
        }
    }

    private string NormalizeBase64(string content, string path)
    {
        // GitHub wraps Base64 lines. Only reuse the original string if already canonical.
        if (content.AsSpan().IndexOfAny('\r', '\n', ' ') < 0 && !content.Contains('\t') && Base64.IsValid(content))
            return content;

        return DecodeBase64(content, path, reencode: true);
    }

    public async ValueTask<FileCommit?> Move(string owner, string repo, string sourcePath, string destPath, string? message = null, string branch = "main",
        string? authorName = null, string? authorEmail = null, CancellationToken cancellationToken = default)
    {
        sourcePath = sourcePath.TrimStart('/');
        destPath = destPath.TrimStart('/');
        GitHubFileStoreLog.Move(_logger, sourcePath, destPath, owner, repo, null);

        FileCommit? copyCommit;
        string? sourceSha;
        try
        {
            // Delete only the version that was copied, even if the source changes during the write.
            (copyCommit, sourceSha) = await CopyCore(owner, repo, sourcePath, destPath, message, branch, authorName, authorEmail, cancellationToken)
                .NoSync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Copy step failed during move from '{SourcePath}' to '{DestPath}'. Move aborted.", sourcePath, destPath);
            throw;
        }

        try
        {
            FileCommit? deleteCommit = await DeleteCore(owner, repo, sourcePath, message, branch, authorName, authorEmail, sourceSha, cancellationToken)
                .NoSync();
            if (_logger.IsEnabled(LogLevel.Debug))
                GitHubFileStoreLog.SourceDeleted(_logger, sourcePath, deleteCommit?.Commit?.Sha, null);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to delete original file '{SourcePath}' after copy. Manual cleanup may be required.", sourcePath);
            throw;
        }

        return copyCommit;
    }

    public ValueTask<ContentFile> GetMetadata(string owner, string repo, string path, CancellationToken cancellationToken = default)
    {
        path = path.TrimStart('/');
        GitHubFileStoreLog.GetMetadata(_logger, path, owner, repo, null);
        // This is simply an alias of Get, reserved for future metadata-only implementations.
        return Get(owner, repo, path, cancellationToken);
    }

    public string GetRawDownloadUrl(string owner, string repo, string path, string branch = "main")
    {
        path = path.TrimStart('/');
        GitHubFileStoreLog.GetUrl(_logger, path, owner, repo, branch, null);
        // Format: https://raw.githubusercontent.com/{owner}/{repo}/{branch}/{path}
        return $"https://raw.githubusercontent.com/{owner}/{repo}/{branch}/{path}";
    }

    public async ValueTask<IReadOnlyList<FileCommit>> DeleteDirectory(string owner, string repo, string path, string? message = null, string branch = "main",
        string? authorName = null, string? authorEmail = null, CancellationToken cancellationToken = default)
    {
        path = path.TrimStart('/');
        GitHubFileStoreLog.DeleteDirectory(_logger, path, owner, repo, branch, null);

        List<ContentDirectoryItem> contents;
        try
        {
            contents = await ListItems(owner, repo, path, branch, cancellationToken)
                .NoSync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to list contents of directory '{Path}' for deletion.", path);
            throw;
        }

        var commits = new List<FileCommit>();

        foreach (ContentDirectoryItem item in contents)
        {
            string? itemPath = GetDirectoryItemValue(item, "path") as string;
            if (itemPath == null)
                continue;

            try
            {
                if (GetDirectoryItemValue(item, "type") as string == "dir")
                {
                    IReadOnlyList<FileCommit> nestedCommits = await DeleteDirectory(owner, repo, itemPath, message, branch, authorName, authorEmail,
                            cancellationToken)
                        .NoSync();
                    commits.AddRange(nestedCommits);
                    continue;
                }

                FileCommit? commit = await Delete(owner, repo, itemPath, message, branch, authorName, authorEmail, cancellationToken)
                    .NoSync();
                if (commit != null)
                {
                    commits.Add(commit);
                    if (_logger.IsEnabled(LogLevel.Debug))
                        GitHubFileStoreLog.FileDeleted(_logger, itemPath, commit.Commit?.Sha, null);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to delete file '{Path}'. Continuing with remaining files.", itemPath);
                continue;
            }
        }

        GitHubFileStoreLog.DirectoryDeleted(_logger, path, commits.Count, null);
        return commits;
    }

    public async ValueTask<IReadOnlyList<FileCommit>> DeleteRepositoryContents(string owner, string repo, string? message = null, string branch = "main",
        string? authorName = null, string? authorEmail = null, CancellationToken cancellationToken = default)
    {
        GitHubFileStoreLog.DeleteContents(_logger, owner, repo, branch, null);

        try
        {
            // Start from the root directory
            return await DeleteDirectory(owner, repo, "", message, branch, authorName, authorEmail, cancellationToken)
                .NoSync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to delete repository contents for '{Owner}/{Repo}'.", owner, repo);
            throw;
        }
    }

    private static object? GetDirectoryItemValue(ContentDirectoryItem item, string name)
    {
        if (!item.AdditionalData.TryGetValue(name, out object? value))
            return null;

        return value is UntypedNode node ? node.GetValue() : value;
    }

    private static string GetDefaultMessage(string operation, string path)
    {
        return $"[File Store Update] {operation} {path} at {DateTimeOffset.UtcNow:yyyy-MM-dd HH:mm:ss} UTC";
    }
}
