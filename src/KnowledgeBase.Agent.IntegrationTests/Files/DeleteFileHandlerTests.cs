using KnowledgeBase.Agent.Files;
using KnowledgeBase.Agent.Files.Errors;

using Microsoft.Extensions.Logging.Abstractions;

namespace KnowledgeBase.Agent.IntegrationTests.Files;

public sealed class DeleteFileHandlerTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();
    private readonly DeleteFileHandler _handler = new(NullLogger<DeleteFileHandler>.Instance);

    public void Dispose() => _directory.Dispose();

    [Test]
    public async Task AFileIsOpenElsewhereForAMoment()
    {
        string path = _directory.File("finding.json");
        await File.WriteAllTextAsync(path, "{}");

        // A reader that does not share deletion, as File.ReadAllText opens it. Windows refuses the delete meanwhile.
        Result<bool, DeleteFileError> deleted;
        Task released;
        using (FileStream reader = new(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            released = Task.Delay(TimeSpan.FromMilliseconds(100)).ContinueWith(_ => reader.Dispose(), TaskScheduler.Default);
            deleted = await _handler.Handle(new DeleteFileRequest(path));
        }

        await released;

        ItShouldDeleteTheFileOnceItIsFree();

        void ItShouldDeleteTheFileOnceItIsFree()
        {
            deleted.IsSuccess.ShouldBeTrue(deleted.IsFailure ? deleted.Error.Message : null);
            File.Exists(path).ShouldBeFalse();
        }
    }
}
