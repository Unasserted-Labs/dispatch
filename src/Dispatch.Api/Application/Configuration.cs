using System.Text.Json;
using Dispatch.Domain;
using static Dispatch.Domain.Rules;

namespace Dispatch.Application;

public sealed partial class Mailbox
{
    sealed record AgentConfig(int Version=1,string Instructions="", int Minutes=0,bool Enabled=false,bool Paused=false,
        bool OnInbound=false,bool AutoSend=false,string Ai="off",string PolicyOwner="owner",string ScheduleOwner="owner");
    AgentConfig Config => db.Get("agent",new AgentConfig());
    bool Running => Config is { Enabled:true, Paused:false, Ai:not "off" } && !Paused;
    object ChangeConfig(string op,JsonElement input)
    {
        var config = Config;
        if (op is "update_instructions" or "set_schedule" && Number(input,"version",1,int.MaxValue,0)!=config.Version)
            throw new DomainError("Agent configuration changed. Refresh first.",409);
        if (op == "resume_agent" && !config.Enabled) throw new DomainError("Owner must enable the agent first.",409);
        var updated = op switch {
            "update_instructions" => config with { Instructions = Text(input,"instructions",12000), PolicyOwner=actor },
            "set_schedule" => config with { Minutes = Number(input,"minutes",0,10080,0), ScheduleOwner=actor },
            "pause_agent" => config with { Paused=true },
            "resume_agent" => config with { Paused=false },
            _ => throw new DomainError("Invalid configuration command.")
        };
        if (updated.Minutes is >0 and <5) throw new DomainError("Choose zero or at least five minutes.");
        return SaveConfig(op,updated);
    }
    AgentConfig SaveConfig(string op, AgentConfig config)
    {
        var next = config with { Version=config.Version+1 };
        db.Atomic(() => {
            db.Set("agent",next);
            db.Log(actor,op,$"Agent version {next.Version}");
        });
        return next;
    }
}
