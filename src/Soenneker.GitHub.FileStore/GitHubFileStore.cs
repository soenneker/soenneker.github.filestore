using Microsoft.Extensions.Logging;
using Microsoft.Kiota.Abstractions.Serialization;
using Soenneker.Extensions.Arrays.Bytes;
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
using System.Linq;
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
        _logger.LogInformation("Getting file '{Path}' from '{Owner}/{Repo}'.", path, owner, repo);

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

        ReposGetContent200Response? response;
        try
        {
            response = await client.Repos[owner][repo]
                                   .Contents[path]
                                   .GetAsync(requestConfiguration: requestConfiguration => requestConfiguration.QueryParameters.Ref = branch,
                                       cancellationToken: cancellationToken)
                                   .NoSync();
        }
        catch (BasicError ex) when (ex.ResponseStatusCode == 404)
        {
            throw new FileNotFoundException($"File not found: {path}", ex);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error retrieving content for '{Path}'.", path);
            throw;
        }

        if (response?.ContentFile == null)
        {
            var message = $"File not found: {path}";
            _logger.LogWarning(message);
            throw new FileNotFoundException(message);
        }

        if (_logger.IsEnabled(LogLevel.Debug))
            _logger.LogDebug("Successfully retrieved '{Path}'. SHA: {Sha}", path, response.ContentFile.Sha);
        return response.ContentFile;
    }

    public async ValueTask<string> Read(string owner, string repo, string path, CancellationToken cancellationToken = default)
    {
        path = path.TrimStart('/');
        _logger.LogInformation("Reading file '{Path}' as string from '{Owner}/{Repo}'.", path, owner, repo);

        byte[] bytes;
        try
        {
            bytes = await ReadToBytes(owner, repo, path, cancellationToken)
                .NoSync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to read file '{Path}' to bytes.", path);
            throw;
        }

        string result = bytes.ToStr();
        if (_logger.IsEnabled(LogLevel.Debug))
            _logger.LogDebug("Read {Length} bytes from '{Path}'.", bytes.Length, path);
        return result;
    }

    public ValueTask<byte[]> ReadToBytes(string owner, string repo, string path, CancellationToken cancellationToken = default)
    {
        return ReadToBytes(owner, repo, path, null, cancellationToken);
    }

    private async ValueTask<byte[]> ReadToBytes(string owner, string repo, string path, string? branch, CancellationToken cancellationToken)
    {
        path = path.TrimStart('/');
        _logger.LogInformation("Reading file '{Path}' as bytes from '{Owner}/{Repo}'.", path, owner, repo);

        ContentFile contentFile;
        try
        {
            contentFile = await Get(owner, repo, path, branch, cancellationToken)
                .NoSync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get content for '{Path}'.", path);
            throw;
        }

        if (contentFile.Content == null)
        {
            var message = $"File not found: {path}";
            _logger.LogWarning(message);
            throw new FileNotFoundException(message);
        }

        byte[] data;
        if (contentFile.Encoding?.ToLowerInvariantFast() == "base64")
        {
            data = contentFile.Content.ToBytesFromBase64();
            if (_logger.IsEnabled(LogLevel.Debug))
                _logger.LogDebug("Decoded base64 content for '{Path}', resulting in {Length} bytes.", path, data.Length);
        }
        else
        {
            data = contentFile.Content.ToBytes();
            if (_logger.IsEnabled(LogLevel.Debug))
                _logger.LogDebug("Converted content for '{Path}' to bytes, length {Length}.", path, data.Length);
        }

        return data;
    }

    public async ValueTask ReadToFile(string owner, string repo, string path, string filePath, CancellationToken cancellationToken = default)
    {
        path = path.TrimStart('/');
        _logger.LogInformation("Reading '{Path}' from '{Owner}/{Repo}' and writing to local path '{FilePath}'.", path, owner, repo, filePath);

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
            _logger.LogDebug("Successfully wrote '{Path}' to '{FilePath}'.", path, filePath);
    }

    public async ValueTask<FileCommit?> Write(string owner, string repo, string path, string content, string? message = null, string branch = "main",
        string? authorName = null, string? authorEmail = null, CancellationToken cancellationToken = default)
    {
        path = path.TrimStart('/');
        _logger.LogInformation("Writing string content to '{Path}' in '{Owner}/{Repo}' on branch '{Branch}'.", path, owner, repo, branch);

        byte[] bytes = content.ToBytes();
        return await WriteBytes(owner, repo, path, bytes, message, branch, authorName, authorEmail, cancellationToken)
            .NoSync();
    }

    public async ValueTask<FileCommit?> WriteFromFile(string owner, string repo, string path, string filePath, string? message = null, string branch = "main",
        string? authorName = null, string? authorEmail = null, CancellationToken cancellationToken = default)
    {
        path = path.TrimStart('/');
        _logger.LogInformation("Reading local file '{LocalFilePath}' and writing to '{Path}' in '{Owner}/{Repo}' on branch '{Branch}'.", filePath, path, owner,
            repo, branch);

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

    public async ValueTask<FileCommit?> WriteBytes(string owner, string repo, string path, byte[] content, string? message = null, string branch = "main",
        string? authorName = null, string? authorEmail = null, CancellationToken cancellationToken = default)
    {
        path = path.TrimStart('/');
        _logger.LogInformation("Writing binary content to '{Path}' in '{Owner}/{Repo}' on branch '{Branch}'.", path, owner, repo, branch);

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
            Content = Convert.ToBase64String(content),
            Branch = branch,
            Author = authorName != null && authorEmail != null
                ? new ReposCreateOrUpdateFileContentsRequestAuthor
                {
                    Name = authorName,
                    Email = authorEmail
                }
                : null
        };

        try
        {
            ContentFile existing = await Get(owner, repo, path, branch, cancellationToken)
                .NoSync();
            requestBody.Sha = existing.Sha;
            if (_logger.IsEnabled(LogLevel.Debug))
                _logger.LogDebug("Existing file '{Path}' found. Using SHA '{Sha}' for update.", path, existing.Sha);
        }
        catch (FileNotFoundException)
        {
            if (_logger.IsEnabled(LogLevel.Debug))
                _logger.LogDebug("No existing file at '{Path}'; creating new.", path);
        }

        FileCommit? commit;
        try
        {
            commit = await client.Repos[owner][repo]
                                 .Contents[path]
                                 .PutAsync(requestBody, cancellationToken: cancellationToken)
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
                _logger.LogDebug("Write to '{Path}' succeeded. Commit SHA: {Sha}", path, commit.Commit?.Sha);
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
        _logger.LogInformation("Writing directory '{LocalDirectory}' to '{RootPath}' in '{Owner}/{Repo}' on branch '{Branch}'.", localDirPath, rootPath, owner,
            repo, branch);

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

        foreach (string filePath in filePaths)
        {
            string relativePath = Path.GetRelativePath(localDirPath, filePath)
                                      .Replace('\\', '/');
            var gitHubPath = $"{rootPath.TrimEnd('/')}/{relativePath}";

            if (_logger.IsEnabled(LogLevel.Debug))
                _logger.LogDebug("Processing file '{LocalFilePath}', mapping to '{GitHubPath}'.", filePath, gitHubPath);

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
                        _logger.LogDebug("Successfully wrote '{GitHubPath}'. Commit SHA: {Sha}", gitHubPath, commit.Commit?.Sha);
                }
            }
            catch (Exception ex) when (!(ex is BasicError))
            {
                _logger.LogError(ex, "Failed to write file '{GitHubPath}'. Skipping.", gitHubPath);
                continue;
            }
        }

        _logger.LogInformation("Completed writing directory. Total commits: {Count}", commits.Count);
        return commits;
    }

    public async ValueTask<FileCommit?> Delete(string owner, string repo, string path, string? message = null, string branch = "main",
        string? authorName = null, string? authorEmail = null, CancellationToken cancellationToken = default)
    {
        path = path.TrimStart('/');
        _logger.LogInformation("Deleting file '{Path}' from '{Owner}/{Repo}' on branch '{Branch}'.", path, owner, repo, branch);

        ContentFile existingFile;
        try
        {
            existingFile = await Get(owner, repo, path, branch, cancellationToken)
                .NoSync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to retrieve existing file '{Path}' for deletion.", path);
            throw;
        }

        var requestBody = new ReposDeleteFileRequest
        {
            Message = message ?? GetDefaultMessage("Delete", path),
            Sha = existingFile.Sha,
            Branch = branch,
            Author = authorName != null && authorEmail != null
                ? new ReposDeleteFileRequestAuthor
                {
                    Name = authorName,
                    Email = authorEmail
                }
                : null
        };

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

        FileCommit? commit;
        try
        {
            commit = await client.Repos[owner][repo]
                                 .Contents[path]
                                 .DeleteAsync(requestBody, cancellationToken: cancellationToken)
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
                _logger.LogDebug("Deleted '{Path}'. Commit SHA: {Sha}", path, commit.Commit?.Sha);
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

        return directoryItems.Select(item => new ContentFile
                             {
                                 Name = GetDirectoryItemValue(item, "name") as string,
                                 Path = GetDirectoryItemValue(item, "path") as string,
                                 Sha = GetDirectoryItemValue(item, "sha") as string,
                                 Size = GetDirectoryItemValue(item, "size") is { } size ? Convert.ToInt32(size) : null,
                                 Type = FileType.File,
                                 Url = GetDirectoryItemValue(item, "url") as string
                             })
                             .ToArray();
    }

    private async ValueTask<List<ContentDirectoryItem>> ListItems(string owner, string repo, string path, string? branch,
        CancellationToken cancellationToken)
    {
        path = path.TrimStart('/');
        _logger.LogInformation("Listing contents of directory '{Path}' in '{Owner}/{Repo}'.", path, owner, repo);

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
                                   .GetAsync(requestConfiguration: requestConfiguration => requestConfiguration.QueryParameters.Ref = branch,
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
            _logger.LogDebug("Found {Count} items in '{Path}'.", items.Count, path);
        return items;
    }

    public async ValueTask<bool> Exists(string owner, string repo, string path, CancellationToken cancellationToken = default)
    {
        path = path.TrimStart('/');
        _logger.LogInformation("Checking existence of '{Path}' in '{Owner}/{Repo}'.", path, owner, repo);

        try
        {
            await Get(owner, repo, path, cancellationToken)
                .NoSync();
            if (_logger.IsEnabled(LogLevel.Debug))
                _logger.LogDebug("'{Path}' exists in '{Owner}/{Repo}'.", path, owner, repo);
            return true;
        }
        catch (FileNotFoundException)
        {
            if (_logger.IsEnabled(LogLevel.Debug))
                _logger.LogDebug("'{Path}' does not exist in '{Owner}/{Repo}'.", path, owner, repo);
            return false;
        }
    }

    public async ValueTask<FileCommit?> Copy(string owner, string repo, string sourcePath, string destPath, string? message = null, string branch = "main",
        string? authorName = null, string? authorEmail = null, CancellationToken cancellationToken = default)
    {
        sourcePath = sourcePath.TrimStart('/');
        destPath = destPath.TrimStart('/');
        _logger.LogInformation("Copying file from '{SourcePath}' to '{DestPath}' in '{Owner}/{Repo}'.", sourcePath, destPath, owner, repo);

        byte[] content;
        try
        {
            content = await ReadToBytes(owner, repo, sourcePath, branch, cancellationToken)
                .NoSync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to read source file '{SourcePath}'. Copy aborted.", sourcePath);
            throw;
        }

        try
        {
            FileCommit? commit = await WriteBytes(owner, repo, destPath, content, message, branch, authorName, authorEmail, cancellationToken)
                .NoSync();
            if (_logger.IsEnabled(LogLevel.Debug))
                _logger.LogDebug("Copied '{SourcePath}' to '{DestPath}'. Commit SHA: {Sha}", sourcePath, destPath, commit?.Commit?.Sha);
            return commit;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to write copied content to '{DestPath}'.", destPath);
            throw;
        }
    }

    public async ValueTask<FileCommit?> Move(string owner, string repo, string sourcePath, string destPath, string? message = null, string branch = "main",
        string? authorName = null, string? authorEmail = null, CancellationToken cancellationToken = default)
    {
        sourcePath = sourcePath.TrimStart('/');
        destPath = destPath.TrimStart('/');
        _logger.LogInformation("Moving file from '{SourcePath}' to '{DestPath}' in '{Owner}/{Repo}'.", sourcePath, destPath, owner, repo);

        FileCommit? copyCommit;
        try
        {
            copyCommit = await Copy(owner, repo, sourcePath, destPath, message, branch, authorName, authorEmail, cancellationToken)
                .NoSync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Copy step failed during move from '{SourcePath}' to '{DestPath}'. Move aborted.", sourcePath, destPath);
            throw;
        }

        try
        {
            FileCommit? deleteCommit = await Delete(owner, repo, sourcePath, message, branch, authorName, authorEmail, cancellationToken)
                .NoSync();
            if (_logger.IsEnabled(LogLevel.Debug))
                _logger.LogDebug("Deleted original file '{SourcePath}' after move. Commit SHA: {Sha}", sourcePath, deleteCommit?.Commit?.Sha);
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
        _logger.LogInformation("Getting metadata for '{Path}' in '{Owner}/{Repo}'.", path, owner, repo);
        // This is simply an alias of Get, reserved for future metadata-only implementations.
        return Get(owner, repo, path, cancellationToken);
    }

    public string GetRawDownloadUrl(string owner, string repo, string path, string branch = "main")
    {
        path = path.TrimStart('/');
        _logger.LogInformation("Generating raw download URL for '{Path}' in '{Owner}/{Repo}' on branch '{Branch}'.", path, owner, repo, branch);
        // Format: https://raw.githubusercontent.com/{owner}/{repo}/{branch}/{path}
        return $"https://raw.githubusercontent.com/{owner}/{repo}/{branch}/{path}";
    }

    public async ValueTask<IReadOnlyList<FileCommit>> DeleteDirectory(string owner, string repo, string path, string? message = null, string branch = "main",
        string? authorName = null, string? authorEmail = null, CancellationToken cancellationToken = default)
    {
        path = path.TrimStart('/');
        _logger.LogInformation("Deleting directory '{Path}' and its contents from '{Owner}/{Repo}' on branch '{Branch}'.", path, owner, repo, branch);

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
                        _logger.LogDebug("Deleted file '{Path}'. Commit SHA: {Sha}", itemPath, commit.Commit?.Sha);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to delete file '{Path}'. Continuing with remaining files.", itemPath);
                continue;
            }
        }

        _logger.LogInformation("Completed deleting directory '{Path}'. Total commits: {Count}", path, commits.Count);
        return commits;
    }

    public async ValueTask<IReadOnlyList<FileCommit>> DeleteRepositoryContents(string owner, string repo, string? message = null, string branch = "main",
        string? authorName = null, string? authorEmail = null, CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("Deleting all contents from repository '{Owner}/{Repo}' on branch '{Branch}'.", owner, repo, branch);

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
