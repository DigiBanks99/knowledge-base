using KnowledgeBase.Agent.Files.Errors;
using KnowledgeBase.Agent.Wiki;

namespace KnowledgeBase.Agent.Files;

public record ListFilesRequest(string DirectoryPath, bool IncludeDirectories = false);

/// <summary>What listing a directory can fail with.</summary>
internal union ListFilesFailure(DirectoryNotFoundError, DirectoryReadError);

internal sealed class ListFilesHandler(ILogger<ListFilesHandler> logger)
{
    public Result<IEnumerable<string>, ListFilesFailure> Handle(ListFilesRequest request)
    {
        if (!Directory.Exists(request.DirectoryPath))
        {
            logger.DirectoryNotFound(request.DirectoryPath);
            return (ListFilesFailure)new DirectoryNotFoundError(request.DirectoryPath);
        }

        try
        {
            logger.ListingFilesInDirectory(request.DirectoryPath);
            string[] files = Directory.GetFiles(request.DirectoryPath);
            return request.IncludeDirectories
                ? [.. Directory.GetDirectories(request.DirectoryPath), .. files]
                : files;
        }
        catch (IOException ex)
        {
            logger.FailedToReadDirectoryFiles(request.DirectoryPath, ex);
            return (ListFilesFailure)new DirectoryReadError(request.DirectoryPath);
        }
    }
}
