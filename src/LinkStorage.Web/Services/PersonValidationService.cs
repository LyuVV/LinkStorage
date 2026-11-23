using LinkStorage.Web.Models;
using LinkStorage.Web.Options;
using Microsoft.Extensions.Options;

namespace LinkStorage.Web.Services;

public interface IPersonValidationService
{
    void Validate(IPersonFields fields, IReadOnlyDictionary<string, Dictionary<string, string>>? professions);
}

public sealed class PersonValidationService(
    IOptionsMonitor<ProfessionSchemas> schemas,
    ILogger<PersonValidationService> logger) : IPersonValidationService
{
    public void Validate(IPersonFields fields, IReadOnlyDictionary<string, Dictionary<string, string>>? professions)
    {
        if (string.IsNullOrWhiteSpace(fields.LastName))
        {
            throw new BadRequestException("Last name is required.");
        }

        if (string.IsNullOrWhiteSpace(fields.FirstName))
        {
            throw new BadRequestException("First name is required.");
        }

        if (string.IsNullOrWhiteSpace(fields.Gender))
        {
            throw new BadRequestException("Gender is required.");
        }

        if (fields.LastName.Trim().Length > 100 || fields.FirstName.Trim().Length > 100 ||
            (fields.MiddleName?.Length ?? 0) > 100 ||
            (fields.BirthPlace?.Length ?? 0) > 200 ||
            (fields.Nationality?.Length ?? 0) > 100 ||
            (fields.Citizenship?.Length ?? 0) > 100 ||
            fields.Gender.Trim().Length > 50)
        {
            throw new BadRequestException("One or more person fields are too long.");
        }

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        if (fields.BirthDate > today || fields.DeathDate > today)
        {
            throw new BadRequestException("Dates cannot be in the future.");
        }

        if (fields.BirthDate is { } birth && fields.DeathDate is { } death && death < birth)
        {
            throw new BadRequestException("Death date cannot be before birth date.");
        }

        if (professions is null)
        {
            return;
        }

        var registered = schemas.CurrentValue;
        foreach (var (profession, attributes) in professions)
        {
            if (!registered.TryGetValue(profession, out var schema))
            {
                logger.LogWarning("Unknown profession '{Profession}' was supplied; saving without required-field validation.", profession);
                continue;
            }

            var missing = schema.Required
                .Where(key => !attributes.TryGetValue(key, out var value) || string.IsNullOrWhiteSpace(value))
                .ToArray();
            if (missing.Length > 0)
            {
                throw new BadRequestException(
                    $"Profession '{profession}' is missing required attribute(s): {string.Join(", ", missing)}.");
            }
        }
    }
}
