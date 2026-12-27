using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using BoardingHouse.Api.Authorization;
using BoardingHouse.Api.Common;
using BoardingHouse.Application.Common;
using BoardingHouse.Application.DTOs.Invoices;
using BoardingHouse.Application.Services;

namespace BoardingHouse.Api.Controllers;

[ApiController]
[Authorize]
public class InvoiceSendingController(IInvoiceSendingService invoiceSendingService) : ControllerBase
{
    [HttpGet("api/invoices/{id:guid}/recipients")]
    [RequireOrganizationScopedPermission(PermissionResources.Invoice, PermissionActions.Read)]
    public async Task<ActionResult<ApiResponse<List<InvoiceRecipientResponse>>>> GetRecipients(
        Guid id, CancellationToken cancellationToken)
    {
        var recipients = await invoiceSendingService.GetRecipientsAsync(id, cancellationToken);
        return Ok(new ApiResponse<List<InvoiceRecipientResponse>> { Data = recipients });
    }

    [HttpGet("api/invoices/{id:guid}/reminders")]
    [RequireOrganizationScopedPermission(PermissionResources.Invoice, PermissionActions.Read)]
    public async Task<ActionResult<ApiResponse<List<InvoiceReminderResponse>>>> GetReminders(
        Guid id, CancellationToken cancellationToken)
    {
        var reminders = await invoiceSendingService.GetRemindersAsync(id, cancellationToken);
        return Ok(new ApiResponse<List<InvoiceReminderResponse>> { Data = reminders });
    }

    [HttpPost("api/invoices/{id:guid}/send")]
    [RequireOrganizationScopedPermission(PermissionResources.Invoice, PermissionActions.Update)]
    public async Task<ActionResult<ApiResponse<InvoiceDetailResponse>>> Send(Guid id, CancellationToken cancellationToken)
    {
        var invoice = await invoiceSendingService.SendAsync(id, cancellationToken);
        return Ok(new ApiResponse<InvoiceDetailResponse> { Data = invoice });
    }

    [HttpPost("api/properties/{propertyId:guid}/invoices/send")]
    [RequireOrganizationScopedPermission(PermissionResources.Invoice, PermissionActions.Update)]
    public async Task<ActionResult<ApiResponse<SendInvoicesResponse>>> SendForProperty(
        Guid propertyId, [FromBody] SendInvoicesRequest request, CancellationToken cancellationToken)
    {
        var result = await invoiceSendingService.SendForPropertyAsync(propertyId, request, cancellationToken);
        return Ok(new ApiResponse<SendInvoicesResponse> { Data = result });
    }
}
