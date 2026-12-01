using FluentValidation;
using Microsoft.Extensions.DependencyInjection;

namespace Furniture.Application;

/// <summary>
/// One place to register everything the Application layer provides
/// (business services, validators). Program.cs calls this once.
/// </summary>
public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        // Finds every AbstractValidator<T> in this project and registers it.
        services.AddValidatorsFromAssembly(typeof(DependencyInjection).Assembly, includeInternalTypes: true);
        return services;
    }
}
