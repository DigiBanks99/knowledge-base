namespace KnowledgeBase.Agent.Common;

internal static class TaskResultExtensions
{
    internal static Result<IReadOnlyCollection<T>, TError> ZipResults<T, TError>(
        this IEnumerable<Result<IReadOnlyCollection<T>, TError>> results)
    {
        IEnumerable<Result<IReadOnlyCollection<T>, TError>> enumerable =
            results as Result<IReadOnlyCollection<T>, TError>[]
            ?? results.ToArray();
        foreach (Result<IReadOnlyCollection<T>, TError> result in enumerable)
        {
            if (result.IsFailure)
            {
                return Result.Failure<IReadOnlyCollection<T>, TError>(result.Error);
            }
        }

        return Result
            .Success<IReadOnlyCollection<T>, TError>(enumerable.SelectMany(r => r.Value).ToList());
    }

    internal static async Task<Result<IReadOnlyCollection<T>, TError>> ZipResultsAsync<T, TError>(
        this IEnumerable<Task<Result<IReadOnlyCollection<T>, TError>>> results)
    {
        IEnumerable<Result<IReadOnlyCollection<T>, TError>> taskResults = await Task.WhenAll(results);

        return taskResults.ZipResults();
    }
}
