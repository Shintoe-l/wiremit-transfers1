using Npgsql;
using Wiremit.Api.Models;
using Wiremit.Api.Services;

namespace Wiremit.Api.Data;

public class TransferRepository
{
    private readonly NpgsqlDataSource _dataSource;

    public TransferRepository(NpgsqlDataSource dataSource)
    {
        _dataSource = dataSource;
    }

    public async Task<bool> CanConnectAsync(CancellationToken ct = default)
    {
        try
        {
            await using var conn = await _dataSource.OpenConnectionAsync(ct);
            await using var cmd = new NpgsqlCommand("SELECT 1", conn);
            await cmd.ExecuteScalarAsync(ct);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public async Task<bool> CustomerExistsAsync(long customerId, CancellationToken ct = default)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        await using var cmd = new NpgsqlCommand(
            "SELECT EXISTS(SELECT 1 FROM customers WHERE id = @id)", conn);
        cmd.Parameters.AddWithValue("id", customerId);
        return (bool)(await cmd.ExecuteScalarAsync(ct))!;
    }

    public async Task<bool> RecipientBelongsToCustomerAsync(
        long recipientId, long customerId, CancellationToken ct = default)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        await using var cmd = new NpgsqlCommand(
            "SELECT EXISTS(SELECT 1 FROM recipients WHERE id = @rid AND customer_id = @cid)",
            conn);
        cmd.Parameters.AddWithValue("rid", recipientId);
        cmd.Parameters.AddWithValue("cid", customerId);
        return (bool)(await cmd.ExecuteScalarAsync(ct))!;
    }

    public async Task<TransferDto> CreateTransferAsync(
        long customerId, long recipientId, decimal amount, CancellationToken ct = default)
    {
        var fee = FeeCalculator.Calculate(amount);
        var total = amount + fee;

        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        await using var cmd = new NpgsqlCommand("""
            INSERT INTO transfers (customer_id, recipient_id, amount, fee, total, status)
            VALUES (@customerId, @recipientId, @amount, @fee, @total, 'PENDING')
            RETURNING id, customer_id, recipient_id, amount, fee, total, status, created_at
            """, conn);

        cmd.Parameters.AddWithValue("customerId", customerId);
        cmd.Parameters.AddWithValue("recipientId", recipientId);
        cmd.Parameters.AddWithValue("amount", amount);
        cmd.Parameters.AddWithValue("fee", fee);
        cmd.Parameters.AddWithValue("total", total);

        await using var reader = await cmd.ExecuteReaderAsync(ct);
        await reader.ReadAsync(ct);
        return MapTransfer(reader);
    }

    public async Task<TransferDto?> GetTransferAsync(long id, CancellationToken ct = default)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        await using var cmd = new NpgsqlCommand("""
            SELECT id, customer_id, recipient_id, amount, fee, total, status, created_at
            FROM transfers WHERE id = @id
            """, conn);
        cmd.Parameters.AddWithValue("id", id);

        await using var reader = await cmd.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct))
            return null;
        return MapTransfer(reader);
    }

    /// <summary>
    /// Cancels a PENDING transfer atomically.
    /// Returns the updated transfer, or null if not found / not PENDING.
    /// The single UPDATE ... WHERE status='PENDING' RETURNING makes concurrent cancels safe.
    /// </summary>
    public async Task<(TransferDto? Transfer, bool FoundButNotPending)> CancelTransferAsync(
        long id, CancellationToken ct = default)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);

        // First check existence so we can distinguish 404 vs 409
        await using (var checkCmd = new NpgsqlCommand(
            "SELECT status FROM transfers WHERE id = @id", conn))
        {
            checkCmd.Parameters.AddWithValue("id", id);
            var statusObj = await checkCmd.ExecuteScalarAsync(ct);
            if (statusObj is null)
                return (null, false); // not found

            if ((string)statusObj != "PENDING")
                return (null, true); // found but not cancellable
        }

        // Atomic cancel
        await using var cmd = new NpgsqlCommand("""
            UPDATE transfers
            SET status = 'CANCELLED'
            WHERE id = @id AND status = 'PENDING'
            RETURNING id, customer_id, recipient_id, amount, fee, total, status, created_at
            """, conn);
        cmd.Parameters.AddWithValue("id", id);

        await using var reader = await cmd.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct))
        {
            // Race: another request cancelled it between the check and the update
            return (null, true);
        }
        return (MapTransfer(reader), false);
    }

    public async Task<IReadOnlyList<TransferDto>> GetCustomerTransfersAsync(
        long customerId, string? status, CancellationToken ct = default)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);

        var sql = """
            SELECT id, customer_id, recipient_id, amount, fee, total, status, created_at
            FROM transfers
            WHERE customer_id = @customerId
            """;

        if (status is not null)
            sql += " AND status = @status";

        sql += " ORDER BY created_at DESC";

        await using var cmd = new NpgsqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("customerId", customerId);
        if (status is not null)
            cmd.Parameters.AddWithValue("status", status);

        var list = new List<TransferDto>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            list.Add(MapTransfer(reader));
        return list;
    }

    public async Task<IReadOnlyList<CustomerDto>> GetCustomersAsync(CancellationToken ct = default)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        await using var cmd = new NpgsqlCommand(
            "SELECT id, name, email FROM customers ORDER BY id", conn);

        var list = new List<CustomerDto>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            list.Add(new CustomerDto(
                reader.GetInt64(0),
                reader.GetString(1),
                reader.GetString(2)));
        }
        return list;
    }

    public async Task<IReadOnlyList<RecipientDto>> GetCustomerRecipientsAsync(
        long customerId, CancellationToken ct = default)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        await using var cmd = new NpgsqlCommand("""
            SELECT id, customer_id, name, account_number
            FROM recipients
            WHERE customer_id = @customerId
            ORDER BY id
            """, conn);
        cmd.Parameters.AddWithValue("customerId", customerId);

        var list = new List<RecipientDto>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            list.Add(new RecipientDto(
                reader.GetInt64(0),
                reader.GetInt64(1),
                reader.GetString(2),
                reader.GetString(3)));
        }
        return list;
    }

    private static TransferDto MapTransfer(NpgsqlDataReader reader) =>
        new(
            reader.GetInt64(0),
            reader.GetInt64(1),
            reader.GetInt64(2),
            reader.GetDecimal(3),
            reader.GetDecimal(4),
            reader.GetDecimal(5),
            reader.GetString(6),
            reader.GetFieldValue<DateTimeOffset>(7));
}
