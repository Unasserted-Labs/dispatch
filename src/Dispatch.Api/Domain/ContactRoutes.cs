namespace Dispatch.Domain;

public sealed partial class Workspace
{
    public List<ContactRoute> ContactRoutes { get; set; } = [];
}

// Email remains the reviewed SMTP destination. These routes are for human outreach.
public sealed class ContactRoute : Record
{
    public string ContactId { get; set; } = "";
    public string Kind { get; set; } = "";
    public string Destination { get; set; } = "";
    public string Source { get; set; } = "";
    public string Notes { get; set; } = "";
    public string Status { get; set; } = "Observed";
}
