namespace BoardingHouse.Domain.Entities;

public record GatewayCheckoutAccount(
    string MerchantCode, string SecretEncrypted, string? AccessKey, int CredentialsVersion);
