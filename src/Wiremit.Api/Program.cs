using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;
using Npgsql;
using Wiremit.Api.Data;
using Wiremit.Api.Models;

var builder = WebApplication.CreateBuilder(args);

// ----- Configuration -----
// Prefer ConnectionStrings__Default, fall back to individual POSTGRES_* env vars.
var configuredConnectionString = builder.Configuration.GetConnectionString("Default");

var connectionString = !string.IsNullOrWhiteSpace(configuredConnectionString)
    ? configuredConnectionString
    : BuildConnectionStringFromEnv();

builder.Services.AddNpgsqlDataSource(connectionString);
builder.Services.AddScoped<TransferRepository>();

builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
    options.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
    options.SerializerOptions.NumberHandling = JsonNumberHandling.Strict;
});

builder.Services.AddCors(options =>
{
    options.AddPolicy("AngularDev", policy =>
        policy.WithOrigins("http://localhost:4200")
              .AllowAnyHeader()
              .AllowAnyMethod());
});

builder.Services.AddProblemDetails();

var app = builder.Build();

app.UseExceptionHandler(errorApp =>
{
    errorApp.Run(async context =>
    {
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        context.Response.ContentType = "application/problem+json";
        await context.Response.WriteAsJsonAsync(new ProblemDetails
        {
            Status = 400,
            Title = "Malformed request",
            Detail = "The request body could not be parsed. Ensure JSON is valid and fields have correct types."
        });
    });
});

app.UseCors("AngularDev");

// ----- Endpoints -----

app.MapGet("/health", async (TransferRepository repo) =>
{
    var ok = await repo.CanConnectAsync();
    return ok
        ? Results.Ok(new { status = "ok" })
        : Results.Json(new { status = "unavailable" }, statusCode: StatusCodes.Status503ServiceUnavailable);
});

app.MapPost("/transfers", async (
    CreateTransferRequest? body,
    TransferRepository repo) =>
{
    if (body is null)
        return Problem(400, "Request body is required.");

    if (body.Amount < 10m || body.Amount > 1000m)
        return Problem(400, "Amount must be between 10 and 1000 inclusive.");

    var amount = Math.Round(body.Amount, 2, MidpointRounding.AwayFromZero);
    if (amount != body.Amount)
        return Problem(400, "Amount must have at most 2 decimal places.");

    if (body.CustomerId <= 0)
        return Problem(400, "customerId is required and must be a positive integer.");

    if (body.RecipientId <= 0)
        return Problem(400, "recipientId is required and must be a positive integer.");

    if (!await repo.CustomerExistsAsync(body.CustomerId))
        return Problem(400, $"Customer {body.CustomerId} does not exist.");

    if (!await repo.RecipientBelongsToCustomerAsync(body.RecipientId, body.CustomerId))
        return Problem(400, $"Recipient {body.RecipientId} does not belong to customer {body.CustomerId}.");

    var transfer = await repo.CreateTransferAsync(body.CustomerId, body.RecipientId, amount);
    return Results.Created($"/transfers/{transfer.Id}", transfer);
});

app.MapGet("/transfers/{id:long}", async (long id, TransferRepository repo) =>
{
    var transfer = await repo.GetTransferAsync(id);
    return transfer is null ? Results.NotFound() : Results.Ok(transfer);
});

app.MapPatch("/transfers/{id:long}/cancel", async (long id, TransferRepository repo) =>
{
    var (transfer, foundButNotPending) = await repo.CancelTransferAsync(id);

    if (transfer is not null)
        return Results.Ok(transfer);

    if (foundButNotPending)
        return Results.Conflict(new ProblemDetails
        {
            Status = 409,
            Title = "Conflict",
            Detail = "Transfer is not in PENDING status and cannot be cancelled."
        });

    return Results.NotFound();
});

app.MapGet("/customers/{id:long}/transfers", async (
    long id,
    string? status,
    TransferRepository repo) =>
{
    if (!await repo.CustomerExistsAsync(id))
        return Results.NotFound();

    if (status is not null)
    {
        var valid = new[] { "PENDING", "PAID", "FAILED", "CANCELLED" };
        if (!valid.Contains(status, StringComparer.OrdinalIgnoreCase))
            return Problem(400, $"Invalid status '{status}'. Allowed values: PENDING, PAID, FAILED, CANCELLED.");

        status = status.ToUpperInvariant();
    }

    var transfers = await repo.GetCustomerTransfersAsync(id, status);
    return Results.Ok(transfers);
});

// Supporting endpoints for the Angular UI
app.MapGet("/customers", async (TransferRepository repo) =>
{
    var customers = await repo.GetCustomersAsync();
    return Results.Ok(customers);
});

app.MapGet("/customers/{id:long}/recipients", async (long id, TransferRepository repo) =>
{
    if (!await repo.CustomerExistsAsync(id))
        return Results.NotFound();

    var recipients = await repo.GetCustomerRecipientsAsync(id);
    return Results.Ok(recipients);
});

app.Run();

// ----- Helpers -----

static string BuildConnectionStringFromEnv()
{
    var host = Environment.GetEnvironmentVariable("POSTGRES_HOST") ?? "localhost";
    var port = Environment.GetEnvironmentVariable("POSTGRES_PORT") ?? "5432";
    var db   = Environment.GetEnvironmentVariable("POSTGRES_DB")   ?? "wiremit";
    var user = Environment.GetEnvironmentVariable("POSTGRES_USER") ?? "wiremit";
    var pass = Environment.GetEnvironmentVariable("POSTGRES_PASSWORD") ?? "wiremit";
    return $"Host={host};Port={port};Database={db};Username={user};Password={pass}";
}

static IResult Problem(int status, string detail) =>
    Results.Json(new ProblemDetails
    {
        Status = status,
        Title = status == 400 ? "Bad Request" : "Error",
        Detail = detail
    }, statusCode: status);

// Make Program visible to the test project
public partial class Program { }
