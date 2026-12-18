using KnowledgeBase.Agent.Files.Errors;
using KnowledgeBase.Agent.Notes.Commands;
using KnowledgeBase.Agent.Wiki;
using KnowledgeBase.Agent.Wiki.Commands;

namespace KnowledgeBase.Agent.Notes.Endpoints;

public sealed record CaptureNoteRequest(string Content);
public sealed record CaptureNoteRequestRecorded(string Name);

internal static class CaptureNote
{
    extension(IEndpointRouteBuilder endpoints)
    {
        public IEndpointRouteBuilder MapCaptureNote()
        {
            endpoints
                .MapPost(string.Empty, Handle)
                .WithName(nameof(CaptureNote))
                .WithSummary("Capture Note")
                .WithDescription("Capture a note and store it in the file system.")
                .Produces<CaptureNoteRequestRecorded>(StatusCodes.Status201Created)
                .Produces(StatusCodes.Status400BadRequest)
                .Produces(StatusCodes.Status409Conflict)
                .Produces(StatusCodes.Status500InternalServerError);

            return endpoints;
        }
    }

    private static async Task<Microsoft.AspNetCore.Http.IResult> Handle(
        CaptureNoteRequest request,
        TimeProvider timeProvider,
        CaptureWikiNoteCommandHandler handler)
    {
        string name = $"note-{timeProvider.GetUtcNow():yyyy-MM-dd-HHmmss}";

        CaptureWikiNoteCommand createWikiSourceCommand = new(name, request.Content);
        return await handler
            .Handle(createWikiSourceCommand, CancellationToken.None)
            .Match(
                filePath => Results.Created($"/api/notes/{Path.GetFileName(filePath)}", new CaptureNoteRequestRecorded(Path.GetFileName(filePath))),
                error => Results.Problem(error.Message, statusCode: error switch
                {
                    ValidationError => StatusCodes.Status400BadRequest,
                    FileConflictError => StatusCodes.Status409Conflict,
                    DirectoryCreateError or FileWriteError => StatusCodes.Status500InternalServerError
                }));
    }
}
