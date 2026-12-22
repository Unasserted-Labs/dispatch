using System.Text.Json;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

namespace Dispatch.Agents;

public interface IAgentRuntime
{
    Task<Proposal> Execute(IAIProvider model, AgentInput input,
        Func<CancellationToken,Task<string?>>? readHistory, CancellationToken ct);
}

// Per-run agent. No shared memory, arbitrary identifiers, network or submission tools.
public sealed class MicrosoftAgentRuntime : IAgentRuntime
{
    public async Task<Proposal> Execute(IAIProvider model, AgentInput input,
        Func<CancellationToken,Task<string?>>? readHistory, CancellationToken ct)
    {
        using var client = new ProposalClient(model, input with { CanReadThread = readHistory != null && model.SupportsActions });
        List<AITool> tools = [];
        if (readHistory != null)
            tools.Add(AIFunctionFactory.Create(readHistory, name: "GetThread", description: "Earlier messages from this conversation only"));
        var agent = new ChatClientAgent(client, name: "Mailbox", tools: tools);
        var result = await agent.RunAsync(JsonSerializer.Serialize(new { input.Subject, input.Body }), cancellationToken:ct);
        var proposal = JsonSerializer.Deserialize<Proposal>(result.Text) ?? throw new ProviderFailure("Empty proposal");
        // More context is useful to a reviewer. Never automatically release historical content.
        if ((client.UsedTool || !model.SupportsActions) && proposal.Action=="Actions")
            return new("Decision","Review actions requiring earlier messages.");
        return (client.UsedTool || !model.SupportsActions) && proposal.Action=="Reply"
            ? proposal with { Action="Draft" } : proposal;
    }

    // Preserve the provider's structured schema and billing-specific transport. Translate
    // just the enumerated read request to a framework function call, with no model arguments.
    sealed class ProposalClient(IAIProvider model, AgentInput input) : IChatClient
    {
        int turns;
        public bool UsedTool { get; private set; }
        public async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            if (++turns > 2) throw new ProviderFailure("Agent turn limit");
            if (turns==2)
            {
                var history = messages.SelectMany(m=>m.Contents).OfType<FunctionResultContent>().LastOrDefault();
                if (history?.Exception!=null || history?.Result==null || history.Result.ToString() is null or "" or "null")
                    return Answer(new("Decision","History unavailable"));
                input = input with { History=history.Result.ToString(), CanReadThread=false };
            }
            var proposal = await model.Propose(input, cancellationToken);
            if (proposal.Action!="ReadThread") return Answer(proposal);
            if (!input.CanReadThread || turns!=1) return Answer(new("Decision","Tool limit reached"));
            UsedTool = true;
            return new ChatResponse(new ChatMessage(ChatRole.Assistant, [new FunctionCallContent("history","GetThread",new Dictionary<string,object?>())]));
        }
        static ChatResponse Answer(Proposal proposal) => new(new ChatMessage(ChatRole.Assistant,JsonSerializer.Serialize(proposal)));
        public object? GetService(Type serviceType, object? serviceKey=null) => serviceKey==null && serviceType.IsInstanceOfType(this) ? this : null;
        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages,
            ChatOptions? options=null,CancellationToken cancellationToken=default) => throw new NotSupportedException();
        public void Dispose() { }
    }
}
