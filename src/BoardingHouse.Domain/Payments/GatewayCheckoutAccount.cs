namespace BoardingHouse.Domain.Payments;

public record GatewayCheckoutAccount(
    string MerchantCode, string SecretEncrypted, string? AccessKey, int CredentialsVersion);
