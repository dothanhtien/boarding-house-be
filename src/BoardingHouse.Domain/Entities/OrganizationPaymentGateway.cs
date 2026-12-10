using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Entities.Enums;

namespace BoardingHouse.Domain.Entities;

public class OrganizationPaymentGateway : AuditableEntity, IAggregateRoot
{
    public const int MerchantCodeMaxLength = 50;
    public const int AccessKeyMaxLength = 100;
    public const int FirstCredentialsVersion = 1;
    public const string NotAvailableMessage = "Online payment through this gateway is not available for the organization";
    public const string SecretRequiredMessage = "Secret is required";
    public const string AccessKeyRequiredMessage = "AccessKey is required for this gateway";
    public const string AccessKeyNotUsedMessage = "AccessKey is not used by this gateway";

    public Guid OrganizationId { get; private set; }
    public PaymentGateway Gateway { get; private set; }
    public string MerchantCode { get; private set; } = null!;

    /// <summary>
    /// MoMo accessKey: part of the signed data but useless without the secret, so it is stored and returned in clear.
    /// Null for gateways that have none (<see cref="PaymentGatewayExtensions.UsesAccessKey"/>).
    /// </summary>
    public string? AccessKey { get; private set; }

    public string SecretEncrypted { get; private set; } = null!;

    public bool IsActive { get; private set; }

    /// <summary>
    /// Version of <see cref="MerchantCode"/> + <see cref="AccessKey"/> + <see cref="SecretEncrypted"/>, increased on
    /// every change of any of them; each payment link records the version it was signed with, the replaced ones stay in
    /// <see cref="CredentialHistories"/>.
    /// </summary>
    public int CredentialsVersion { get; private set; }

    private readonly List<OrganizationPaymentGatewayCredentialHistory> _credentialHistories = [];

    public IReadOnlyCollection<OrganizationPaymentGatewayCredentialHistory> CredentialHistories => _credentialHistories;

    private OrganizationPaymentGateway() { }

    public static OrganizationPaymentGateway Create(
        Guid organizationId,
        PaymentGateway gateway,
        string merchantCode,
        string? secretEncrypted,
        bool isActive,
        Guid createdBy,
        DateTimeOffset now,
        string? accessKey = null)
    {
        var account = new OrganizationPaymentGateway
        {
            OrganizationId = organizationId,
            Gateway = gateway,
            CredentialsVersion = FirstCredentialsVersion,
            CreatedBy = createdBy
        };

        account.Update(merchantCode, secretEncrypted, isActive, createdBy, now, accessKey);
        return account;
    }

    public void Update(
        string merchantCode,
        string? secretEncrypted,
        bool isActive,
        Guid changedBy,
        DateTimeOffset now,
        string? accessKey = null)
    {
        var code = merchantCode?.Trim();
        var key = string.IsNullOrWhiteSpace(accessKey) ? null : accessKey.Trim();

        if (string.IsNullOrEmpty(code))
        {
            throw new DomainException("MerchantCode is required");
        }

        if (code.Length > MerchantCodeMaxLength)
        {
            throw new DomainException($"MerchantCode must not exceed {MerchantCodeMaxLength} characters");
        }

        if (Gateway.UsesAccessKey() && key is null)
        {
            throw new DomainException(AccessKeyRequiredMessage);
        }

        if (!Gateway.UsesAccessKey() && key is not null)
        {
            throw new DomainException(AccessKeyNotUsedMessage);
        }

        if (key is { Length: > AccessKeyMaxLength })
        {
            throw new DomainException($"AccessKey must not exceed {AccessKeyMaxLength} characters");
        }

        if (string.IsNullOrEmpty(secretEncrypted) && string.IsNullOrEmpty(SecretEncrypted))
        {
            throw new DomainException(SecretRequiredMessage);
        }

        var secretReplaced = !string.IsNullOrEmpty(secretEncrypted);
        var isCreated = !string.IsNullOrEmpty(SecretEncrypted);
        if (isCreated && (secretReplaced || code != MerchantCode || key != AccessKey))
        {
            _credentialHistories.Add(new OrganizationPaymentGatewayCredentialHistory(
                Id, CredentialsVersion, MerchantCode, SecretEncrypted, changedBy, now, AccessKey));
            CredentialsVersion++;
        }

        MerchantCode = code;
        AccessKey = key;
        SecretEncrypted = secretReplaced ? secretEncrypted! : SecretEncrypted;
        IsActive = isActive;
    }

    public GatewayCheckoutAccount GetCheckoutAccount() =>
        IsActive
            ? new GatewayCheckoutAccount(MerchantCode, SecretEncrypted, AccessKey, CredentialsVersion)
            : throw DomainException.Conflict(NotAvailableMessage);
}
