using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Testcontainers.PostgreSql;
using Xunit;

namespace Wiremit.Api.Tests;

public class TransferApiTests : IAsyncLifetime, IClassFixture<TransferApiFixture>
{
    private readonly TransferApiFixture _fixture;
    private readonly HttpClient _client;

    public TransferApiTests(TransferApiFixture fixture)
    {
        _fixture = fixture;
        _client = fixture.CreateClient();
    }

    public Task InitializeAsync() => Task.CompletedTask;
    public Task DisposeAsync() => Task.CompletedTask;

    // ---------- Health ----------

    [Fact]
    public async Task Health_ReturnsOk()
    {
        var response = await _client.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("ok", body.GetProperty("status").GetString());
    }

    // ---------- POST /transfers ----------

    [Fact]
    public async Task CreateTransfer_HappyPath_Returns201WithLocation()
    {
        var payload = new { customerId = 1L, recipientId = 1L, amount = 100.00m };
        var response = await _client.PostAsJsonAsync("/transfers", payload);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.NotNull(response.Headers.Location);

        var transfer = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(100.00m, transfer.GetProperty("amount").GetDecimal());
        Assert.Equal(3.00m, transfer.GetProperty("fee").GetDecimal());
        Assert.Equal(103.00m, transfer.GetProperty("total").GetDecimal());
        Assert.Equal("PENDING", transfer.GetProperty("status").GetString());
    }

    [Fact]
    public async Task CreateTransfer_AmountBelowMinimum_Returns400()
    {
        var payload = new { customerId = 1L, recipientId = 1L, amount = 9.99m };
        var response = await _client.PostAsJsonAsync("/transfers", payload);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains("between 10 and 1000", problem.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task CreateTransfer_AmountAboveMaximum_Returns400()
    {
        var payload = new { customerId = 1L, recipientId = 1L, amount = 1000.01m };
        var response = await _client.PostAsJsonAsync("/transfers", payload);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task CreateTransfer_UnknownCustomer_Returns400()
    {
        var payload = new { customerId = 99999L, recipientId = 1L, amount = 50m };
        var response = await _client.PostAsJsonAsync("/transfers", payload);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains("does not exist", problem.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task CreateTransfer_RecipientNotBelongingToCustomer_Returns400()
    {
        // Recipient 3 belongs to customer 2, not customer 1
        var payload = new { customerId = 1L, recipientId = 3L, amount = 50m };
        var response = await _client.PostAsJsonAsync("/transfers", payload);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains("does not belong", problem.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task CreateTransfer_MalformedJson_Returns400()
    {
        var content = new StringContent("{ not json", Encoding.UTF8, "application/json");
        var response = await _client.PostAsync("/transfers", content);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task CreateTransfer_MissingFields_Returns400()
    {
        var payload = new { customerId = 1L }; // missing recipientId and amount
        var response = await _client.PostAsJsonAsync("/transfers", payload);
        // amount defaults to 0 → out of range
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // ---------- Cancel ----------

    [Fact]
    public async Task Cancel_PendingTransfer_Succeeds()
    {
        // Create a fresh PENDING transfer
        var create = await _client.PostAsJsonAsync("/transfers",
            new { customerId = 1L, recipientId = 1L, amount = 25m });
        var created = await create.Content.ReadFromJsonAsync<JsonElement>();
        var id = created.GetProperty("id").GetInt64();

        var response = await _client.PatchAsync($"/transfers/{id}/cancel", null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var transfer = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("CANCELLED", transfer.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Cancel_NonPending_Returns409()
    {
        // Transfer id 1 in sample data is PAID
        var response = await _client.PatchAsync("/transfers/1/cancel", null);
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Cancel_UnknownId_Returns404()
    {
        var response = await _client.PatchAsync("/transfers/999999/cancel", null);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // ---------- GET ----------

    [Fact]
    public async Task GetTransfer_Exists_Returns200()
    {
        var response = await _client.GetAsync("/transfers/1");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task GetTransfer_Missing_Returns404()
    {
        var response = await _client.GetAsync("/transfers/999999");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task GetCustomerTransfers_WithStatusFilter_Works()
    {
        var response = await _client.GetAsync("/customers/1/transfers?status=PENDING");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var list = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(JsonValueKind.Array, list.ValueKind);
    }

    [Fact]
    public async Task GetCustomerTransfers_InvalidStatus_Returns400()
    {
        var response = await _client.GetAsync("/customers/1/transfers?status=BOGUS");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task GetCustomers_ReturnsList()
    {
        var response = await _client.GetAsync("/customers");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var list = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(list.GetArrayLength() >= 3);
    }
}

/// <summary>
/// Shared fixture: starts a Postgres container, applies schema.sql, and builds the test server.
/// </summary>
public class TransferApiFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder()
        .WithImage("postgres:16-alpine")
        .WithDatabase("wiremit")
        .WithUsername("wiremit")
        .WithPassword("wiremit")
        .Build();

    private WebApplicationFactory<Program>? _factory;

    public HttpClient CreateClient() => _factory!.CreateClient();

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();

        var schemaPath = Path.Combine(AppContext.BaseDirectory, "schema.sql");

        // Apply schema via psql-compatible connection
        await using var conn = new Npgsql.NpgsqlConnection(_postgres.GetConnectionString());
        await conn.OpenAsync();
        var schema = await File.ReadAllTextAsync(schemaPath);
        await using var cmd = new Npgsql.NpgsqlCommand(schema, conn);
        await cmd.ExecuteNonQueryAsync();

        var connectionString = _postgres.GetConnectionString();

        _factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseSetting("ConnectionStrings:Default", connectionString);
            });
    }

    public async Task DisposeAsync()
    {
        if (_factory is not null)
            await _factory.DisposeAsync();
        await _postgres.DisposeAsync();
    }
}
