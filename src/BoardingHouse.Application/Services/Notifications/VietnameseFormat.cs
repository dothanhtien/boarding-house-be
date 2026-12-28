using System.Globalization;
using BoardingHouse.Domain.Common;

namespace BoardingHouse.Application.Services.Notifications;

// Built by hand, not CultureInfo("vi-VN"): the server may run without ICU culture data
public static class VietnameseFormat
{
    private static readonly NumberFormatInfo Numbers = new()
    {
        NumberGroupSeparator = ".",
        NumberDecimalSeparator = ","
    };

    public static string Money(decimal amount) => $"{amount.ToString("#,0.##", Numbers)} VND";

    public static string Date(DateOnly date) => date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    public static string Month(BillingMonth month) => Month(month.FirstDay);

    public static string Month(DateOnly date) => date.ToString("MM/yyyy", CultureInfo.InvariantCulture);
}
