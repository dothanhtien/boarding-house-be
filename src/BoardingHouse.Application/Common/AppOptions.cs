namespace BoardingHouse.Application.Common;

public class AppOptions
{
    public const string SectionName = "App";

    // The root of the frontend: the API appends the path of the page a notification opens
    public string PortalBaseUrl { get; init; } = "";
}
