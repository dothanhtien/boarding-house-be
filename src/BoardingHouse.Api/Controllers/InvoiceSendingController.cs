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
}
