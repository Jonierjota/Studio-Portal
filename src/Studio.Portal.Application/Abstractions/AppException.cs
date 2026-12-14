namespace Studio.Portal.Application.Abstractions;

/// <summary>Error de aplicación traducido a ProblemDetails. Los mensajes son seguros para mostrar.</summary>
public sealed class AppException(int status, string code, string message, IReadOnlyDictionary<string, string[]>? errors = null)
    : Exception(message)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
    public IReadOnlyDictionary<string, string[]>? Errors { get; } = errors;

    public static AppException NotFound(string message = "El recurso no existe o no tienes acceso.") => new(404, "NOT_FOUND", message);
    public static AppException Forbidden(string message = "No tienes permiso para esta operación.") => new(403, "FORBIDDEN", message);
    public static AppException Validation(string message, params string[] errors) =>
        new(400, "VALIDATION", message, new Dictionary<string, string[]> { ["errors"] = errors.Length == 0 ? [message] : errors });
    public static AppException Conflict(string code, string message) => new(409, code, message);
}
