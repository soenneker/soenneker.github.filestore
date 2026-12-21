using Microsoft.Extensions.Logging;
using System;

namespace Soenneker.GitHub.FileStore;

internal static class GitHubFileStoreLog
{
    internal static readonly Action<ILogger, string?, string?, string?, Exception?> Get =
        LoggerMessage.Define<string?, string?, string?>(LogLevel.Information, default, "Getting file '{Path}' from '{Owner}/{Repo}'.");

    internal static readonly Action<ILogger, string?, string?, Exception?> Retrieved =
        LoggerMessage.Define<string?, string?>(LogLevel.Debug, default, "Successfully retrieved '{Path}'. SHA: {Sha}");

    internal static readonly Action<ILogger, string?, string?, string?, Exception?> ReadBytes =
        LoggerMessage.Define<string?, string?, string?>(LogLevel.Information, default, "Reading file '{Path}' as string from '{Owner}/{Repo}'.");

    internal static readonly Action<ILogger, int, string?, Exception?> BytesRead =
        LoggerMessage.Define<int, string?>(LogLevel.Debug, default, "Read {Length} bytes from '{Path}'.");

    internal static readonly Action<ILogger, string?, string?, string?, Exception?> ReadText =
        LoggerMessage.Define<string?, string?, string?>(LogLevel.Information, default, "Reading file '{Path}' as bytes from '{Owner}/{Repo}'.");

    internal static readonly Action<ILogger, string?, int, Exception?> Decoded =
        LoggerMessage.Define<string?, int>(LogLevel.Debug, default, "Decoded base64 content for '{Path}', resulting in {Length} bytes.");

    internal static readonly Action<ILogger, string?, int, Exception?> Converted =
        LoggerMessage.Define<string?, int>(LogLevel.Debug, default, "Converted content for '{Path}' to bytes, length {Length}.");

    internal static readonly Action<ILogger, string?, string?, string?, string?, Exception?> Download =
        LoggerMessage.Define<string?, string?, string?, string?>(LogLevel.Information, default, "Reading '{Path}' from '{Owner}/{Repo}' and writing to local path '{FilePath}'.");

    internal static readonly Action<ILogger, string?, string?, Exception?> Downloaded =
        LoggerMessage.Define<string?, string?>(LogLevel.Debug, default, "Successfully wrote '{Path}' to '{FilePath}'.");

    internal static readonly Action<ILogger, string?, string?, string?, string?, Exception?> WriteText =
        LoggerMessage.Define<string?, string?, string?, string?>(LogLevel.Information, default, "Writing string content to '{Path}' in '{Owner}/{Repo}' on branch '{Branch}'.");

    internal static readonly Action<ILogger, string?, string?, string?, string?, string?, Exception?> Upload =
        LoggerMessage.Define<string?, string?, string?, string?, string?>(LogLevel.Information, default, "Reading local file '{LocalFilePath}' and writing to '{Path}' in '{Owner}/{Repo}' on branch '{Branch}'.");

    internal static readonly Action<ILogger, string?, string?, string?, string?, Exception?> WriteBytes =
        LoggerMessage.Define<string?, string?, string?, string?>(LogLevel.Information, default, "Writing binary content to '{Path}' in '{Owner}/{Repo}' on branch '{Branch}'.");

    internal static readonly Action<ILogger, string?, string?, Exception?> Existing =
        LoggerMessage.Define<string?, string?>(LogLevel.Debug, default, "Existing file '{Path}' found. Using SHA '{Sha}' for update.");

    internal static readonly Action<ILogger, string?, Exception?> Missing =
        LoggerMessage.Define<string?>(LogLevel.Debug, default, "No existing file at '{Path}'; creating new.");

    internal static readonly Action<ILogger, string?, string?, Exception?> Written =
        LoggerMessage.Define<string?, string?>(LogLevel.Debug, default, "Write to '{Path}' succeeded. Commit SHA: {Sha}");

    internal static readonly Action<ILogger, string?, string?, string?, string?, string?, Exception?> WriteDirectory =
        LoggerMessage.Define<string?, string?, string?, string?, string?>(LogLevel.Information, default, "Writing directory '{LocalDirectory}' to '{RootPath}' in '{Owner}/{Repo}' on branch '{Branch}'.");

    internal static readonly Action<ILogger, string?, string?, Exception?> ProcessFile =
        LoggerMessage.Define<string?, string?>(LogLevel.Debug, default, "Processing file '{LocalFilePath}', mapping to '{GitHubPath}'.");

    internal static readonly Action<ILogger, string?, string?, Exception?> FileWritten =
        LoggerMessage.Define<string?, string?>(LogLevel.Debug, default, "Successfully wrote '{GitHubPath}'. Commit SHA: {Sha}");

    internal static readonly Action<ILogger, int, Exception?> DirectoryWritten =
        LoggerMessage.Define<int>(LogLevel.Information, default, "Completed writing directory. Total commits: {Count}");

    internal static readonly Action<ILogger, string?, string?, string?, string?, Exception?> Delete =
        LoggerMessage.Define<string?, string?, string?, string?>(LogLevel.Information, default, "Deleting file '{Path}' from '{Owner}/{Repo}' on branch '{Branch}'.");

    internal static readonly Action<ILogger, string?, string?, Exception?> Deleted =
        LoggerMessage.Define<string?, string?>(LogLevel.Debug, default, "Deleted '{Path}'. Commit SHA: {Sha}");

    internal static readonly Action<ILogger, string?, string?, string?, Exception?> List =
        LoggerMessage.Define<string?, string?, string?>(LogLevel.Information, default, "Listing contents of directory '{Path}' in '{Owner}/{Repo}'.");

    internal static readonly Action<ILogger, int, string?, Exception?> Listed =
        LoggerMessage.Define<int, string?>(LogLevel.Debug, default, "Found {Count} items in '{Path}'.");

    internal static readonly Action<ILogger, string?, string?, string?, Exception?> CheckExists =
        LoggerMessage.Define<string?, string?, string?>(LogLevel.Information, default, "Checking existence of '{Path}' in '{Owner}/{Repo}'.");

    internal static readonly Action<ILogger, string?, string?, string?, Exception?> Exists =
        LoggerMessage.Define<string?, string?, string?>(LogLevel.Debug, default, "'{Path}' exists in '{Owner}/{Repo}'.");

    internal static readonly Action<ILogger, string?, string?, string?, Exception?> DoesNotExist =
        LoggerMessage.Define<string?, string?, string?>(LogLevel.Debug, default, "'{Path}' does not exist in '{Owner}/{Repo}'.");

    internal static readonly Action<ILogger, string?, string?, string?, string?, Exception?> Copy =
        LoggerMessage.Define<string?, string?, string?, string?>(LogLevel.Information, default, "Copying file from '{SourcePath}' to '{DestPath}' in '{Owner}/{Repo}'.");

    internal static readonly Action<ILogger, string?, string?, string?, Exception?> Copied =
        LoggerMessage.Define<string?, string?, string?>(LogLevel.Debug, default, "Copied '{SourcePath}' to '{DestPath}'. Commit SHA: {Sha}");

    internal static readonly Action<ILogger, string?, string?, string?, string?, Exception?> Move =
        LoggerMessage.Define<string?, string?, string?, string?>(LogLevel.Information, default, "Moving file from '{SourcePath}' to '{DestPath}' in '{Owner}/{Repo}'.");

    internal static readonly Action<ILogger, string?, string?, Exception?> SourceDeleted =
        LoggerMessage.Define<string?, string?>(LogLevel.Debug, default, "Deleted original file '{SourcePath}' after move. Commit SHA: {Sha}");

    internal static readonly Action<ILogger, string?, string?, string?, Exception?> GetMetadata =
        LoggerMessage.Define<string?, string?, string?>(LogLevel.Information, default, "Getting metadata for '{Path}' in '{Owner}/{Repo}'.");

    internal static readonly Action<ILogger, string?, string?, string?, string?, Exception?> GetUrl =
        LoggerMessage.Define<string?, string?, string?, string?>(LogLevel.Information, default, "Generating raw download URL for '{Path}' in '{Owner}/{Repo}' on branch '{Branch}'.");

    internal static readonly Action<ILogger, string?, string?, string?, string?, Exception?> DeleteDirectory =
        LoggerMessage.Define<string?, string?, string?, string?>(LogLevel.Information, default, "Deleting directory '{Path}' and its contents from '{Owner}/{Repo}' on branch '{Branch}'.");

    internal static readonly Action<ILogger, string?, string?, Exception?> FileDeleted =
        LoggerMessage.Define<string?, string?>(LogLevel.Debug, default, "Deleted file '{Path}'. Commit SHA: {Sha}");

    internal static readonly Action<ILogger, string?, int, Exception?> DirectoryDeleted =
        LoggerMessage.Define<string?, int>(LogLevel.Information, default, "Completed deleting directory '{Path}'. Total commits: {Count}");

    internal static readonly Action<ILogger, string?, string?, string?, Exception?> DeleteContents =
        LoggerMessage.Define<string?, string?, string?>(LogLevel.Information, default, "Deleting all contents from repository '{Owner}/{Repo}' on branch '{Branch}'.");
}
