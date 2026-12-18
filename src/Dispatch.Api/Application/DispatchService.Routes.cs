using Dispatch.Domain;
using System.Text.Json;

namespace Dispatch.Application;

public sealed partial class DispatchService
{
    private static ContactRoute SaveRoute(Workspace w, JsonElement p, Access a)
    {
        var contact = Rules.Find(w.Contacts, Rules.Required(p, "contactId"));
        var kind = Choice(p, "kind", ["Form","WeChat","QQ","PlatformMessage","Agency","Other"], "");
        var destination = Rules.Required(p,"destination",2000);
        if (kind == "Form") destination = WebUrl(destination);
        var source = WebUrl(Rules.Required(p,"source",2000));
        var notes = Rules.Text(p,"notes",1500);
        var status = Choice(p,"status",["Observed","Uncertain","Blocked","PaidOnly"],"Observed");
        var old = w.ContactRoutes.FirstOrDefault(r => r.ContactId == contact.Id && r.Kind == kind && r.Destination == destination);
        if (old != null)
        {
            if (old.Source == source && old.Notes == notes && old.Status == status) return old;
            Rules.Version(old,p);
            if (old.Status != "Observed" && old.Status != status) Owner(a);
            old.Source = source;
            old.Notes = notes;
            old.Status = status;
            old.Version++;
            return old;
        }
        var route = new ContactRoute { ContactId = contact.Id, Kind = kind, Destination = destination,
            Source = source, Notes = notes, Status = status };
        w.ContactRoutes.Add(route);
        return route;
    }
}
