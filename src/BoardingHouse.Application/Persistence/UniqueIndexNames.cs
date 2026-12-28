namespace BoardingHouse.Application.Persistence;

/// <summary>
/// Database names of the unique indexes that services match on when catching
/// <see cref="Exceptions.UniqueConstraintViolationException"/>. The EF configurations in Infrastructure reference
/// these constants, so the name is declared once.
/// </summary>
public static class UniqueIndexNames
{
    public const string DepositReturnLeaseIdLive = "ix_deposit_returns_lease_id_live";
    public const string EmailVerificationTokenTokenHash = "ix_email_verification_tokens_token_hash";
    public const string EmailVerificationTokenUserId = "ix_email_verification_tokens_user_id";
    public const string InvoiceLeaseIdBillingMonth = "ix_invoices_lease_id_billing_month";
    public const string InvoiceOrganizationIdInvoiceNumber = "ix_invoices_organization_id_invoice_number";
    public const string LeaseExpiryNoticeLeaseIdEndDateDaysBefore = "ix_lease_expiry_notices_lease_id_end_date_days_before";
    public const string LeaseOrganizationIdLeaseCode = "ix_leases_organization_id_lease_code";
    public const string LeasePreviousLeaseId = "ix_leases_previous_lease_id";
    public const string LeaseRoomIdActive = "ix_leases_room_id_active";
    public const string MediaAssetEntityTypeEntityId = "ix_media_assets_entity_type_entity_id";
    public const string OrganizationPaymentGatewayCredentialHistoryGatewayIdVersion =
        "ix_org_payment_gateway_credential_histories_gateway_id_version";
    public const string OrganizationPaymentGatewayOrganizationIdGateway = "ix_organization_payment_gateways_organization_id_gateway";
    public const string PasswordResetTokenTokenHash = "ix_password_reset_tokens_token_hash";
    public const string PasswordResetTokenUserId = "ix_password_reset_tokens_user_id";
    public const string PaymentTransactionGatewayGatewayTransactionId = "ix_payment_transactions_gateway_gateway_transaction_id";
    public const string RoomPropertyIdRoomNumber = "ix_rooms_property_id_room_number";
    public const string TaskNoticeTaskIdKindDueDate = "ix_task_notices_task_id_kind_due_date";
    public const string TaskOrganizationIdSourceKey = "ix_tasks_organization_id_source_key";
    public const string TenantProfileIdentityNumber = "ix_tenant_profiles_identity_number";
    public const string TenantProfileUserId = "ix_tenant_profiles_user_id";
    public const string UserEmail = "ix_users_email";
    public const string UserPhone = "ix_users_phone";
    public const string UtilityReadingRoomIdReadingMonthServiceId = "ix_utility_readings_room_id_reading_month_service_id";
    public const string UtilityServicePropertyIdName = "ix_utility_services_property_id_name";
}
