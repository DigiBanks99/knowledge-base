using KnowledgeBase.Agent.Files;
using KnowledgeBase.Agent.Wiki;

using Microsoft.Extensions.Options;

namespace KnowledgeBase.Agent.Notes.Queries;

public record ListWikiNotesQuery();

internal sealed class ListWikiNotesQueryHandler(
    ListFilesHandler listFilesHandler,
    IOptions<WikiConfigurationSettings> options)
{
    public Result<Notes.Models.Notes, ListFilesFailure> Handle(ListWikiNotesQuery _) =>
        GetNewFiles()
            .BindZip(AddProcessingFiles)
            .BindZip(AddProcessedFiles)
            .BindZip(AddFailedFiles)
            .Map(files => new Notes.Models.Notes(files.Item1, files.Item2, files.Item3, files.Item4));

    private Result<IEnumerable<string>, ListFilesFailure> GetNewFiles() => listFilesHandler
        .Handle(new ListFilesRequest(options.Value.NewNotesDirectory));

    private Result<IEnumerable<string>, ListFilesFailure> AddProcessingFiles(
        IEnumerable<string> newFiles) => listFilesHandler
            .Handle(new ListFilesRequest(options.Value.ProcessingNotesDirectory));

    private Result<IEnumerable<string>, ListFilesFailure> AddProcessedFiles(
        IEnumerable<string> newFiles,
        IEnumerable<string> processingFiles) => listFilesHandler
            .Handle(new ListFilesRequest(options.Value.ProcessedNotesDirectory));

    private Result<IEnumerable<string>, ListFilesFailure> AddFailedFiles(
        IEnumerable<string> newFiles,
        IEnumerable<string> processingFiles,
        IEnumerable<string> processedFiles) => listFilesHandler
            .Handle(new ListFilesRequest(options.Value.FailedNotesDirectory));
}
