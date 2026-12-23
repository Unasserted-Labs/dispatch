using Dispatch.Agents;

sealed class RuntimeTests : IAIProvider
{
    public bool SupportsActions => true;
    int turns;
    public Task<Proposal> Propose(AgentInput input, CancellationToken ct)
    {
        turns++;
        if (turns==1 && input.CanReadThread) return Task.FromResult(new Proposal("ReadThread","Need context"));
        if (turns!=2 || input.CanReadThread || input.History?.Contains("history-only")!=true)
            throw new Exception("Unexpected context");
        return Task.FromResult(new Proposal("Reply","Reviewed"));
    }
    public static async Task Run()
    {
        var model=new RuntimeTests();
        var reads=0;
        var result=await new MicrosoftAgentRuntime().Execute(model,new("","","Test","Question?"),
            _=>{ reads++; return Task.FromResult<string?>("history-only"); },default);
        if(reads!=1 || model.turns!=2 || result.Action!="Draft") throw new Exception("History disclosure guard");
        Console.WriteLine("PASS framework tool, bounded follow-up and draft restriction");
    }
}
