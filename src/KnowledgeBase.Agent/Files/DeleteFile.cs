using KnowledgeBase.Agent.Common;
using KnowledgeBase.Agent.Files.Errors;
using KnowledgeBase.Agent.Wiki;

namespace KnowledgeBase.Agent.Files;

public record DeleteFileRequest(string FilePath);

/// <remarks>
/// On Windows a file cannot be deleted while another handle has it open without sharing deletion, such as a reader
/// listing it or a watcher checking that it is complete, so a refused delete is retried while those handles close.
/// </remarks>
internal sealed class DeleteFileHandler(ILogger<DeleteFileHandler> logger)
{
    public async Task<Result<bool, DeleteFileError>> Handle(DeleteFileRequest request)
    {
        try
        {
            logger.DeletingFile(request.FilePath);
            await FileInUseRetry.RunAsync(() => File.Delete(request.FilePath), CancellationToken.None);
            return true;
        }
        catch (Exception ex)
        {
            logger.FailedToDeleteFile(request.FilePath, ex);
            return new DeleteFileError(request.FilePath, ex.Message);
        }
    }
}
