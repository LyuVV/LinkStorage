namespace LinkStorage.Web.Services;

public sealed class BadRequestException(string message) : Exception(message);

public sealed class ConflictException(string message) : Exception(message);
