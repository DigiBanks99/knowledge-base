using System.Text.Json;

using KnowledgeBase.Agent.Common;
using KnowledgeBase.Agent.Files;
using KnowledgeBase.Agent.Files.Errors;
using KnowledgeBase.Agent.Review.Models;
using KnowledgeBase.Agent.Wiki;
using KnowledgeBase.Agent.Wiki.Errors;

using Microsoft.Extensions.Options;

namespace KnowledgeBase.Agent.Review.Queries;

/// <summary>Lists the findings in one state, or every finding when <paramref name="DesiredState"/> is null.</summary>
public record ListFindingsQuery(FindingState? DesiredState);

internal sealed class ListFindingsQueryHandler(
    ILogger<ListFindingsQueryHandler> logger,
    IOptions<WikiConfigurationSettings> options,
    ListFilesHandler listFilesHandler,
    ReadFileHandler readFileHandler)
{
    private readonly WikiConfigurationSettings _settings = options.Value;

    public async Task<Result<IReadOnlyCollection<ReviewFinding>, Error>> Handle(
        ListFindingsQuery request,
        CancellationToken cancellationToken)
    {
        if (request.DesiredState is not (null or FindingState.Open or FindingState.Closed))
        {
            return new ValidationError("UnknownFindingState", $"Unknown finding state: {request.DesiredState}.");
        }

        return await ListFindingFiles(_settings.ReviewClosedFindingsDirectory)
            .Bind(closedFiles => request.DesiredState == FindingState.Closed
                ? Result.Success<IReadOnlyCollection<string>, Error>(closedFiles)
                : ListOpenFindingFiles(closedFiles).Map(IReadOnlyCollection<string> (openFiles) =>
                    request.DesiredState == FindingState.Open ? openFiles : [.. openFiles, .. closedFiles]))
            .Bind(files => ReadAllFindings(files, cancellationToken));
    }

    private Result<IReadOnlyCollection<string>, Error> ListFindingFiles(string directory) => listFilesHandler
        .Handle(new ListFilesRequest(directory))
        .Map(IReadOnlyCollection<string> (files) => [.. files]);

    /// <summary>
    /// Lists the open findings that have no closed copy. Resolving a finding writes its closed copy before it deletes
    /// the open one, so a finding in both folders is resolved: it is being resolved right now, or its open copy could
    /// not be deleted. Either way it is listed once, as closed, and the Editor is not asked to resolve it again.
    /// </summary>
    private Result<IReadOnlyCollection<string>, Error> ListOpenFindingFiles(IReadOnlyCollection<string> closedFiles)
    {
        HashSet<string> closedNames = new(closedFiles.Select(file => Path.GetFileName(file)), StringComparer.OrdinalIgnoreCase);
        return ListFindingFiles(_settings.ReviewOpenFindingsDirectory)
            .Map(IReadOnlyCollection<string> (openFiles) => [.. openFiles.Where(file => !closedNames.Contains(Path.GetFileName(file)))]);
    }

    private async Task<Result<IReadOnlyCollection<ReviewFinding>, Error>> ReadAllFindings(
        IEnumerable<string> files,
        CancellationToken cancellationToken) => await files
            .Select(filePath => ReadFindings(filePath, cancellationToken))
            .ZipResultsAsync();

    private async Task<Result<IReadOnlyCollection<ReviewFinding>, Error>> ReadFindings(
        string filePath,
        CancellationToken cancellationToken) => await readFileHandler
        .Handle(new ReadFileRequest(filePath), cancellationToken)
        .Bind(ReadFindingContent)
        .Map(IReadOnlyCollection<ReviewFinding> (finding) => [finding])
        .OnFailureCompensate(error => SkipUnreadableFinding(filePath, error));

    /// <summary>
    /// A finding that is corrupt (such as one edited by hand), or that was resolved and removed while the findings were
    /// being listed, is skipped, so it cannot hide every other finding from the UI and the Editor.
    /// </summary>
    private Result<IReadOnlyCollection<ReviewFinding>, Error> SkipUnreadableFinding(string filePath, Error error)
    {
        if (error is not (SerializationError or FileNotFoundError))
        {
            return error;
        }

        logger.SkippedUnreadableFinding(filePath, error);
        return Result.Success<IReadOnlyCollection<ReviewFinding>, Error>([]);
    }

    private static Result<ReviewFinding, Error> ReadFindingContent(string content) => Result
        .Try<ReviewFinding, Error>(
            () => JsonSerializer.Deserialize<ReviewFinding>(content, JsonSerializerOptions.Web)
                  ?? throw new JsonException("Deserialized object is null."),
            _ => new SerializationError(content, typeof(ReviewFinding)));
}
