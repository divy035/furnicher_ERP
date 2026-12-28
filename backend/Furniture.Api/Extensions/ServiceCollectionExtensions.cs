using System.Reflection;
using System.Text.Json.Serialization;
using Furniture.Api.Filters;
using Furniture.Api.Middleware;
using Furniture.Api.Swagger;
using Microsoft.OpenApi.Models;

namespace Furniture.Api.Extensions;

/// <summary>
/// Registers the web/API-level services so Program.cs stays short and readable.
/// </summary>
public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddApiServices(this IServiceCollection services)
    {
        // Every request body is validated on the server by its FluentValidation validator.
        services.AddControllers(options =>
            {
                options.Filters.Add<ValidationFilter>();
                // Every error body is application/problem+json. Added as an INSTANCE (not Add<T>()) so its
                // own Order (last) is used; the Add<T>() wrapper would always have Order 0.
                options.Filters.Add(new ProblemContentTypeFilter());
                // FluentValidation is the single source of "required" rules, so every error uses the
                // same camelCase field name and friendly message (MVC would otherwise add its own
                // "The RowVersion field is required." for every non-nullable string).
                options.SuppressImplicitRequiredAttributeForNonNullableReferenceTypes = true;
            })
            // Enums are sent/received as readable text ("Due", "Advance") instead of numbers (0, 1).
            .AddJsonOptions(options =>
            {
                options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
                // A broken request body must never echo the program's own type names back to the caller
                // ("could not be converted to Furniture.Application.DTOs...."). The message is generic instead.
                options.AllowInputFormatterExceptionMessages = false;
            })
            // A file-upload action (IFormFile) would otherwise get an automatic "multipart only" rule that
            // answers 415 BEFORE the login/role check. Without it the role check runs first, and a request
            // without a file simply gets the action's own 400 "choose a file" message.
            .ConfigureApiBehaviorOptions(options => options.SuppressConsumesConstraintForFormFileParameters = true);

        // Safe, standard error format (RFC 7807 "problem details") for every error response.
        services.AddProblemDetails(options =>
        {
            options.CustomizeProblemDetails = ctx =>
                ctx.ProblemDetails.Extensions["traceId"] = ctx.HttpContext.TraceIdentifier;
        });
        services.AddExceptionHandler<GlobalExceptionHandler>();

        // Health checks. Phase 1 adds a database check to this same pipeline.
        services.AddHealthChecks();

        // Swagger / OpenAPI: interactive API documentation (enabled in Development only).
        services.AddEndpointsApiExplorer();
        services.AddSwaggerGen(options =>
        {
            options.SwaggerDoc("v1", new OpenApiInfo
            {
                Title = "Furniture Business API",
                Version = "v1",
                Description = "Customer khata / ledger and mini-ERP API for a furniture business."
            });

            // "Authorize" button in Swagger UI: paste the accessToken from /auth/login.
            options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
            {
                Type = SecuritySchemeType.Http,
                Scheme = "bearer",
                BearerFormat = "JWT",
                Description = "Paste the accessToken returned by POST /api/v1/auth/login (without the word 'Bearer')."
            });
            options.AddSecurityRequirement(new OpenApiSecurityRequirement
            {
                [new OpenApiSecurityScheme
                {
                    Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" }
                }] = Array.Empty<string>()
            });

            // Pre-filled, realistic request bodies in "Try it out" (instead of "string").
            options.SchemaFilter<RequestExamplesSchemaFilter>();
            // Fields that can't be null (e.g. userName) are no longer shown as "nullable".
            options.SupportNonNullableReferenceTypes();

            var xmlFile = $"{Assembly.GetExecutingAssembly().GetName().Name}.xml";
            var xmlPath = Path.Combine(AppContext.BaseDirectory, xmlFile);
            if (File.Exists(xmlPath))
            {
                options.IncludeXmlComments(xmlPath);
            }
        });

        return services;
    }
}
