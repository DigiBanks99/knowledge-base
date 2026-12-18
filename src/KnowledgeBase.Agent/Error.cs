using System.Runtime.CompilerServices;

namespace KnowledgeBase.Agent;

/// <summary>
/// An expected failure. Closed, so every error is declared in this assembly: the cases of a failure union are always
/// errors the API itself defines.
/// </summary>
public closed class Error(
    string code,
    string message) : ICombine
{
    public string Code { get; } = code;
    public string Message { get; } = message;

    public ICombine Combine(ICombine value) => value switch
    {
        AggregateError aggregateError => new AggregateError([.. aggregateError.Errors, this]),
        Error error => new AggregateError([this, error]),
        _ => this
    };

    public override string ToString() => $"{Code}: {Message}";
}

public class ValidationError(string code, string message) : Error(code, message);

/// <summary>Several failures of work done side by side, such as one per topic of a cycle, which are only logged.</summary>
public sealed class AggregateError(IEnumerable<Error> errors) : Error("AggregateError", "Multiple errors occurred")
{
    public IEnumerable<Error> Errors { get; } = errors;
}

/// <summary>
/// What every failure union shares. A handler's failure type is a union of the errors it can fail with, and every case
/// is an <see cref="Agent.Error"/> or another failure union, so its message can be read without knowing which case it
/// holds.
/// </summary>
public static class ErrorUnionExtensions
{
    extension<TUnion>(TUnion union)
        where TUnion : struct, IUnion
    {
        /// <summary>The error the union holds, looking through a nested union.</summary>
        public Error Error => Held(union.Value)
            ?? throw new InvalidOperationException($"The {typeof(TUnion).Name} holds no error.");

        public string Message => union.Error.Message;
    }

    extension<T, TUnion>(Result<T, TUnion> result)
        where TUnion : struct, IUnion
    {
        /// <summary>The result with its failure widened to the <see cref="Agent.Error"/> it holds.</summary>
        public Result<T, Error> AsError() => result.MapError(failure => failure.Error);
    }

    extension<T, TUnion>(Task<Result<T, TUnion>> result)
        where TUnion : struct, IUnion
    {
        public async Task<Result<T, Error>> AsError() => (await result).AsError();
    }

    private static Error? Held(object? value) => value switch
    {
        Error error => error,
        IUnion nested => Held(nested.Value),
        _ => null
    };
}

/// <summary>
/// Widens a precise error type to <see cref="Error"/>, for background work (jobs, watchers, agent tools) whose
/// failures are only logged or reported, never mapped to a status code.
/// </summary>
public static class ErrorWidening
{
    extension<T, TError>(Result<T, TError> result)
        where TError : Error
    {
        public Result<T, Error> AsError() => result.MapError(Error (error) => error);
    }

    extension<T, TError>(Task<Result<T, TError>> result)
        where TError : Error
    {
        public async Task<Result<T, Error>> AsError() => (await result).AsError();
    }

    extension<TError>(UnitResult<TError> result)
        where TError : Error
    {
        public UnitResult<Error> AsError() => result.MapError(Error (error) => error);
    }

    extension<TError>(Task<UnitResult<TError>> result)
        where TError : Error
    {
        public async Task<UnitResult<Error>> AsError() => (await result).AsError();
    }
}
