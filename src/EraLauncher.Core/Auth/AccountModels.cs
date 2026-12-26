using System.Text.Json.Serialization;

namespace EraLauncher.Core.Auth;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AccountType
{
    Microsoft,
    AuthlibInjector,
    Offline
}

public sealed record AccountRecord
{
    public required string Id { get; init; }
    public required AccountType Type { get; init; }
    public required string Username { get; init; }
    public required string Uuid { get; init; }
    public string? AccessToken { get; init; }
    public string? RefreshToken { get; init; }
    public string? AuthlibServerUrl { get; init; }
    public string? SkinPath { get; init; }
    public string? SkinUrl { get; init; }
    public string SkinModel { get; init; } = "classic"; // classic (Steve) | slim (Alex)
    public DateTimeOffset UpdatedUtc { get; init; } = DateTimeOffset.UtcNow;
}

public sealed record DeviceCodePrompt(string UserCode, string VerificationUrl, string Message);

public sealed record AuthOperationResult<T>
{
    public bool IsSuccess { get; init; }
    public T? Data { get; init; }
    public string? ErrorCode { get; init; }
    public string? ErrorMessage { get; init; }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1000", Justification = "Preserve the existing public API for callers.")]
    public static AuthOperationResult<T> Ok(T data) => new() { IsSuccess = true, Data = data };
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1000", Justification = "Preserve the existing public API for callers.")]
    public static AuthOperationResult<T> Fail(string code, string message) => new() { IsSuccess = false, ErrorCode = code, ErrorMessage = message };
}
