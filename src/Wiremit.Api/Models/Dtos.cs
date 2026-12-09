namespace Wiremit.Api.Models;

// Request DTOs
public record CreateTransferRequest(long CustomerId, long RecipientId, decimal Amount);

// Response DTOs — amounts always serialized with 2 decimal places via JsonSerializer options
public record TransferDto(
    long Id,
    long CustomerId,
    long RecipientId,
    decimal Amount,
    decimal Fee,
    decimal Total,
    string Status,
    DateTimeOffset CreatedAt);

public record CustomerDto(long Id, string Name, string Email);

public record RecipientDto(long Id, long CustomerId, string Name, string AccountNumber);
