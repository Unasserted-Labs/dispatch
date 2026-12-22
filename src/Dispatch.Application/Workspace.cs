using Dispatch.Domain;
using Dispatch.Mail;
using System.Text.Json;
using static Dispatch.Domain.Rules;

namespace Dispatch.Application;

public sealed partial class Mailbox
{
    sealed record Document(string Name, string Content);
    sealed record Work(string Id,string Thread,string MessageId,string Kind,string Title,string Value,int Version);
    Document[] Documents => db.Get<Document[]>("documents",[]);
    Work[] Pending => db.Get<Work[]>("attention",[]);
    static readonly string[] Actions = ["Todo","Read","Unread","Label","Move","Archive","Trash","Forward","Compose"];
    Dictionary<string,string> Permissions => db.Get("permissions",Actions.ToDictionary(x=>x,x=>"Off"));
    string[] Targets => db.Get<string[]>("targets",[]);
    FolderInfo[] Folders => db.Get<FolderInfo[]>("folders",[]);

    static string ExtractPdf(string encoded)
    {
        try
        {
            using var pdf=UglyToad.PdfPig.PdfDocument.Open(Convert.FromBase64String(encoded));
            if (pdf.NumberOfPages>120) throw new DomainError("Choose a PDF with up to 120 pages.");
            var text=new System.Text.StringBuilder();
            foreach(var page in pdf.GetPages())
            {
                text.AppendLine(page.Text);
                if(text.Length>180000) throw new DomainError("Extracted text exceeds 180,000 characters.");
            }
            if(string.IsNullOrWhiteSpace(text.ToString())) throw new DomainError("This PDF needs OCR. Import a text copy.");
            return text.ToString();
        }
        catch(DomainError){ throw; }
        catch(Exception){ throw new DomainError("Cannot read this PDF. Try an unencrypted text document."); }
    }

    object Knowledge(string op,JsonElement input)
    {
        var name=Header(Required(input,"name",160));
        var list=Documents.Where(d=>d.Name!=name).ToList();
        if(op=="save_document")
        {
            var content=Flag(input,"pdf") ? ExtractPdf(Required(input,"content",870000)) : Required(input,"content",180000);
            if(content.Contains('\0')) throw new DomainError("Use a text document.");
            list.Add(new(name,content));
        }
        if(list.Count>50 || list.Sum(d=>d.Content.Length)>1000000) throw new DomainError("Mailbox knowledge is limited to 50 documents and one million characters.");
        db.Atomic(()=> { db.Set("documents",list); SaveConfig(op,Config); });
        return new { name };
    }

    string ReferenceText(string query)
    {
        if(Documents.Length==0) return "";
        var terms=System.Text.RegularExpressions.Regex.Split(query.ToLowerInvariant(),@"[^\p{L}\p{N}]+")
            .Where(t=>t.Length>=3).Distinct().Take(100).ToArray();
        var chunks=Documents.SelectMany(d=>d.Content.Chunk(1200).Select(c=>new {d.Name,text=new string(c)}))
            .OrderByDescending(c=>terms.Count(t=>c.text.Contains(t,StringComparison.OrdinalIgnoreCase)))
            .Take(5);
        return JsonSerializer.Serialize(chunks);
    }

    object Policy(JsonElement input)
    {
        var policy=Actions.ToDictionary(x=>x,x=>Required(input,x,12));
        if(policy.Values.Any(x=>x is not ("Off" or "Review" or "Auto"))) throw new DomainError("Unknown permission.");
        var targets=Strings(input,"targets").Select(Email).ToArray();
        if(Number(input,"version",1,int.MaxValue,0)!=Config.Version) throw new DomainError("Agent settings changed.",409);
        db.Atomic(()=> { db.Set("permissions",policy); db.Set("targets",targets); SaveConfig("permissions",Config); });
        return policy;
    }

    object AddWork(MailItem row,string kind,string title,string value="")
    {
        var work = new Work(Id(),row.Thread,row.Id,kind,title,value,Config.Version);
        db.Atomic(() => {
            db.Set("attention",Pending.Append(work).ToArray());
            db.Log(actor,kind,"Added to attention",row.Thread);
        });
        ReviewReady?.Invoke();
        return work;
    }

    async Task<object> ReviewWork(string op,JsonElement input,CancellationToken ct)
    {
        var id=Required(input,"id");
        if(op=="create_todo") return AddWork(Message(id),"Todo",Required(input,"title",250));
        var work=Pending.SingleOrDefault(x=>x.Id==id) ?? throw new DomainError("Already resolved.",409);
        if(op=="approve_action")
        {
            if(work.Kind=="Todo" || work.Version!=Config.Version) throw new DomainError("Action changed. Dismiss it and review the message.",409);
            if(work.Kind=="SuggestTodo") AddWork(Message(work.MessageId),"Todo",work.Value);
            else await ManageFolders("organize",JsonSerializer.SerializeToElement(new {
                id=work.MessageId,kind=work.Kind,folder=work.Value
            }),ct);
        }
        db.Set("attention",Pending.Where(x=>x.Id!=id).ToArray());
        db.Log(actor,op,work.Kind,work.Thread);
        return new {id};
    }

    IMailOrganizer Organizer => Reader!="none" && GetReader() is IMailOrganizer store ? store :
        throw new DomainError("Connect an IMAP reader first.",409);
    async Task<object> ManageFolders(string op,JsonElement input,CancellationToken ct)
    {
        using var timer=CancellationTokenSource.CreateLinkedTokenSource(ct);
        timer.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            if(op=="organize") return await Organize(Message(Required(input,"id")),Required(input,"kind"),Text(input,"folder"),timer.Token);
            if(op=="browse_folder")
            {
                var rows=await Organizer.Browse(Required(input,"folder"),Offset(input),timer.Token);
                return rows;
            }
            var folders=await Organizer.Folders(op=="create_folder"?Required(input,"name",150):null,timer.Token);
            db.Set("folders",folders);
            return folders;
        }
        catch(DomainError) { throw; }
        catch(Exception) { throw new DomainError("Unable to confirm folder operation. Check webmail before retrying.",502); }
    }

    async Task<object> Organize(MailItem row,string kind,string folder,CancellationToken ct)
    {
        if(row.Direction!="inbox" || kind is not ("Read" or "Unread" or "Move" or "Archive" or "Label" or "Trash"))
            throw new DomainError("Choose an inbox message and a filing action.");
        if(kind is "Label" or "Move" && !Folders.Any(f=>f.Name==folder && f.Destination))
            throw new DomainError("Refresh folders and select a destination.");
        await Organizer.Apply(row.External,row.Mid,kind,folder,ct);
        if(kind is "Move" or "Archive" or "Trash")
            db.Use(c=>c.Messages.Where(x=>x.Id==row.Id).ExecuteUpdate(s=>s.SetProperty(x=>x.Direction,"filed")));
        db.Log(actor,kind,"Provider confirmed",row.Thread);
        nextPoll=0;
        Wake();
        return new {kind};
    }

    async Task ApplyProposal(JobEntry job,string body,CancellationToken ct)
    {
        var row=Message(job.Anchor);
        if(job.Requester!="owner" || Config.PolicyOwner!="owner")
            throw new DomainError("Owner policy required.");
        using var doc=JsonDocument.Parse(body);
        var items=doc.RootElement.EnumerateArray().Select(x=>new {
            Kind=Required(x,"kind",20), Value=Text(x,"value",4000), To=Text(x,"to",254), Subject=Text(x,"subject",200)
        }).ToArray();
        var policy=Permissions;
        if(items.Length is <1 or >6 || items.DistinctBy(x=>x.Kind).Count()!=items.Length ||
            items.Count(x=>x.Kind is "Move" or "Archive" or "Trash")>1 ||
            items.Count(x=>x.Kind is "Forward" or "Compose")>1 ||
            items.Count(x=>x.Kind is "Read" or "Unread")>1)
            throw new DomainError("Conflicting actions.");
        foreach(var a in items)
        {
            if(!policy.TryGetValue(a.Kind,out var mode) || mode=="Off" ||
                a.Kind is "Move" or "Label" && !Folders.Any(f=>f.Destination && f.Name==a.Value) ||
                a.Kind=="Todo" && a.Value.Length is <1 or >250 ||
                a.Kind is "Forward" or "Compose" && (!Targets.Contains(Email(a.To)) || a.Value.Length==0))
                throw new DomainError("Action outside owner policy.");
        }
        foreach(var a in items.OrderBy(x=>x.Kind is "Move" or "Archive" or "Trash"))
        {
            if(a.Kind=="Todo" && policy[a.Kind]=="Auto") AddWork(row,"Todo",a.Value);
            else if(a.Kind is "Compose" or "Forward")
            {
                var forward=a.Kind=="Forward";
                var draft=Draft(JsonSerializer.SerializeToElement(new {
                    to=a.To, subject=forward ? "Fwd: "+row.Subject : a.Subject,
                    body=a.Value+(forward ? $"\n\nFrom: {row.Sender}\n{row.Subject}\n\n{row.Body}" : "")
                }));
                if(policy[a.Kind]=="Auto" && job.CanSend && !Documents.Any())
                {
                    await Submit(draft.Id,false,ct,job.Mode);
                    var status=Message(draft.Id).State;
                    if(status is "Unknown" or "Failed")
                    {
                        Finish(job.Id,status,"Verify the outgoing message in Sent before retrying.");
                        return;
                    }
                }
                else ReviewReady?.Invoke();
            }
            else if(policy[a.Kind]=="Review") AddWork(row,a.Kind=="Todo"?"SuggestTodo":a.Kind,(a.Kind+" "+a.Value).Trim()+" · "+row.Subject,a.Value);
            else await Organize(row,a.Kind,a.Value,ct);
        }
        Finish(job.Id,"Completed","Applied mailbox policy");
    }
}
