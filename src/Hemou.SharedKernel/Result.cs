namespace Hemou.SharedKernel;

public class Result
{
    protected Result(bool isSuccess, DomainError error)
    {
        if (isSuccess && error != DomainError.None)
            throw new ArgumentException("Successful result cannot carry an error.", nameof(error));

        if (!isSuccess && error == DomainError.None)
            throw new ArgumentException("Failed result must carry an error.", nameof(error));

        IsSuccess = isSuccess;
        Error = error;
    }

    public bool IsSuccess { get; }
    public bool IsFailure => !IsSuccess;
    public DomainError Error { get; }

    public static Result Success() => new(true, DomainError.None);

    public static Result Failure(DomainError error) => new(false, error);

    public static Result<T> Success<T>(T value) => new(value, true, DomainError.None);

    public static Result<T> Failure<T>(DomainError error) => new(default, false, error);
}
