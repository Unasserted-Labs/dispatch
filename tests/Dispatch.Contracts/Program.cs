using System.Text.Json;
using Dispatch.Agents;
using Dispatch.Application;
using Dispatch.Domain;
using Dispatch.Mail;
using Microsoft.AspNetCore.DataProtection;

if (args is ["--benchmark-startup", ..])
{
    await StartupBenchmark.Run(args);
    return;
}

await RuntimeTests.Run();
await AdapterTests.Run();
await TrayStatusTests.Run();
await InFlightTests.Run();
await OpenAITests.Run();
Console.WriteLine("PASS independent provider registrations, OpenAI protocol tests");

static class AdapterTests
{
    // Adapters in this test are selected through the same registry and commands as built-ins.
    sealed class Sink : IMailSender
    {
        public List<Envelope> Captured { get; } = [];
        public Task Validate(string identity,CancellationToken ct) => Task.CompletedTask;
        public Task<Submission> Submit(Envelope envelope,CancellationToken ct)
        {
            Captured.Add(envelope);
            return Task.FromResult(new Submission(Outcome.Unknown));
        }
    }
    sealed class TextOnly : IAIProvider
    {
        public bool SupportsActions => false;
        public Task<Proposal> Propose(AgentInput input,CancellationToken ct) =>
            Task.FromResult(new Proposal("Reply","This should stay local."));
    }

    public static async Task Run()
    {
        var directory=Directory.CreateTempSubdirectory();
        try
        {
            var sink=new Sink();
            using var box=new Mailbox(directory.FullName,new EphemeralDataProtectionProvider(),"http://127.0.0.1:5288",
                registry => {
                    registry.Sender("sink","Test sink","local",_=>sink);
                    registry.AI("text","Text only","local",_=>new TextOnly());
                });
            string mailboxId="";
            async Task<JsonElement> Call(string operation,object? input=null)
            {
                var req=JsonSerializer.SerializeToElement(new { operation,input=input ?? new {},mailboxId });
                return JsonSerializer.SerializeToElement(await box.Execute(req,null,default),new JsonSerializerOptions(JsonSerializerDefaults.Web));
            }
            static void Check(bool valid) { if(!valid) throw new Exception("Provider contract failed"); }
            mailboxId=(await Call("get_status")).GetProperty("mailboxId").GetString()!;
            mailboxId=(await Call("create_mailbox",new {email="local@example.org"})).GetProperty("mailboxId").GetString()!;
            await Call("configure_mail",new { reader="none",sender="sink" });
            await Call("test_mail");
            try { await Call("sync_mail"); throw new Exception("Sender obtained read access."); }
            catch (DomainError ex) when (ex.Status==409) {}
            Check(!(await Call("list_capabilities")).GetProperty("canSync").GetBoolean());
            var thread = (await Call("capture_inbound",new { from="support@example.org",subject="Help",body="Open today?" })).GetProperty("thread").GetString();
            await Call("configure_ai",new { ai="scripted" });
            Check((await Call("preview_agent",new { thread })).GetProperty("action").GetString()=="Reply");
            await Call("configure_ai",new { ai="text" });
            Check((await Call("preview_agent",new { thread })).GetProperty("action").GetString()=="Draft");
            var status=await Call("get_status");
            Check(status.GetProperty("sender").GetString()=="sink");
            Check((await Call("get_thread",new { thread })).GetArrayLength()==1);
            await Call("set_delivery",new {live=true,confirm="local@example.org"});
            var id=(await Call("save_draft",new { thread,body="Local fixture only" })).GetProperty("id").GetString();
            try { await Call("submit_draft",new { id,live=false }); throw new Exception("Stale mode permitted."); }
            catch (DomainError ex) when (ex.Status==409) {}
            for (int attempt=0;attempt<2;attempt++)
                Check((await Call("submit_draft",new { id,live=true })).GetProperty("state").GetString()=="Unknown");
            Check(sink.Captured.Count==1 && sink.Captured[0].To=="support@example.org");
        }
        finally { directory.Delete(true); }
    }
}
