// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.AppOrchestrator.Api.Core.Extensions;
using FastEndpoints;
using FluentValidation;
using Microsoft.AspNetCore.HttpOverrides;
using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>
/// Entry point for the API application.
/// Configures services, middleware, and runs the application.
/// </summary>
var builder = WebApplication.CreateBuilder(args);

// Add FluentValidation
// Register all validators in the assembly as singletons
builder.Services.AddValidatorsFromAssemblyContaining<Program>(ServiceLifetime.Singleton);

// Add HttpContextAccessor
builder.Services.AddHttpContextAccessor();

// Serialize enums as strings in API payloads
builder.Services.ConfigureHttpJsonOptions(o =>
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

// Add Configuration
// Load and validate application configuration sections
builder.Services.AddAppConfiguration(builder.Configuration);

// Register HttpClient for Keycloak
// Used for communicating with the Keycloak identity server
builder.Services.AddHttpClient("KeycloakClient");

// Configure Logging and Compression
// Set up console logging and response compression
builder.Services.ConfigureLogging();
builder.Services.ConfigureResponseCompression();

// Set up Keycloak and Authentication
// Configure JWT bearer authentication and authorization policies
builder.Services.ConfigureAuthentication(builder.Configuration);
builder.Services.ConfigureAuthorization();

// Give running operations time to finish on shutdown. The 5 second default would kill a
// docker compose up mid-flight and leave a stack half-deployed.
builder.Services.Configure<HostOptions>(o => o.ShutdownTimeout = TimeSpan.FromSeconds(30));

// Add Services and Dependencies
// Register application services in the DI container
builder.Services.ConfigureServices(builder.Configuration);
builder.Services.AddPostgres();

// Configure Swagger and API Documentation
// Set up OpenAPI documentation with OAuth support
builder.Services.AddHealthChecks();

// Configure CORS
// Set up cross-origin resource sharing policies
builder.Services.ConfigureCors(builder.Configuration);

// Add Repositories
// Register data access repositories
builder.Services.ConfigureRepositories();

// Add FastEndpoints
// Register FastEndpoints framework
builder.Services.AddFastEndpoints();

// Configure Swagger with OAuth
builder.Services.ConfigureSwagger();

// Build the application
var app = builder.Build();

// Use Global Exception Handler
app.UseGlobalExceptionHandler();

// Migrate Database
await app.MigrateDatabase();

// Respect reverse proxy headers (Traefik) for scheme/host
var fwdOptions = new ForwardedHeadersOptions
{
    ForwardedHeaders = ForwardedHeaders.XForwardedHost | ForwardedHeaders.XForwardedProto
};
fwdOptions.KnownIPNetworks.Clear();
fwdOptions.KnownProxies.Clear();
app.UseForwardedHeaders(fwdOptions);

app.UseHttpsRedirection();
app.UseCors("AllowAllOrigins");
app.UseAuthentication();
app.UseAuthorization();
app.UseResponseCompression();

// Use FastEndpoints
app.UseFastEndpoints(c =>
{
    c.Endpoints.RoutePrefix = "api";
    c.Endpoints.ShortNames = true;

    // Keep the validation error format of FastEndpoints 5: FluentValidation works with the
    // C# property names (so messages read "'Stack Name' darf nicht leer sein."), and only the
    // error keys are converted with the JSON naming policy ("stackName",
    // "environmentVariables[0].Name", "generalErrors"). FastEndpoints 8 would otherwise
    // camel-case every chain segment and the display names in the messages as well.
    c.Validation.UsePropertyNamingPolicy = false;
    c.Errors.ResponseBuilder = (failures, _, statusCode) =>
    {
        foreach (var failure in failures)
            failure.PropertyName = JsonNamingPolicy.CamelCase.ConvertName(failure.PropertyName);
        return new ErrorResponse(failures, statusCode);
    };

    c.Endpoints.Configurator = ep =>
    {
        // Require authorized user by default for all endpoints
        ep.AuthSchemes("Bearer");
        ep.Policies("AdminOnly");
        ep.Description(x => x.Produces(401));
    };
});
app.UseSwaggerUIWithOAuth();

app.MapHealthChecks("health");

await app.RunAsync();