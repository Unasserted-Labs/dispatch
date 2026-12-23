import { useEffect, useState } from "react";
import { ArrowUpRight, ChevronRight, RefreshCw } from "lucide-react";
import { Focused } from "./Inbox";
import { useClient, useRows, date, Pager, type Message, type Preview } from "./shared";
import { windowCommand } from "./desktop";

type Work = {id:string;thread:string;title:string;kind:string};
type Folder = {name:string;labels:boolean;move:boolean;destination:boolean};
type Plan = {id:string;subject:string;recipient:string;thread:string;due:number;live:boolean};

export function WorkList({open,only}:{open:(thread:string)=>void;only?:string}) {
  const {run,busy}=useClient();
  const tasks=useRows<Work>("list_attention",{});
  return <>{tasks?.filter(t=>!only||t.thread===only).map(t=><div key={t.id} className="line work-row">
    {only?<span>{t.title}</span>:<button onClick={()=>open(t.thread)}>{t.title}</button>}
    {t.kind!=="Todo" && <button disabled={busy} onClick={()=>run("approve_action",{id:t.id})}>Approve</button>}
    <button disabled={busy} onClick={()=>run("complete_todo",{id:t.id})}>{t.kind==="Todo"?"Complete":"Dismiss"}</button>
  </div>)}{!only && tasks?.length===0 && <p>No open tasks.</p>}</>;
}
export function Tasks(){
  const {go}=useClient();
  return <div className="scroll"><div className="content stack"><h2>My tasks and approvals</h2>
    <WorkList open={thread=>go({page:"Inbox",thread})}/></div></div>;
}

export function Overview({compact=false}:{compact?:boolean}) {
  const {status:s,go,report,run}=useClient();
  const [selected,select]=useState<string>();
  const reviews=useRows<Preview>("search_threads",{filter:"review"});
  const activity=useRows<{action:string;detail:string;at:number}>("get_activity",{});
  useEffect(()=>{
    if(!compact || selected || !window.frameDesktop) return;
    const hide=()=>{void windowCommand("close").catch(report)};
    window.addEventListener("blur",hide);
    return ()=>window.removeEventListener("blur",hide);
  },[compact,selected,report]);
  function open(thread:string){
    if(!compact) return go({page:"Inbox",thread});
    void windowCommand("focusTask").then(()=>select(thread)).catch(report);
  }
  const expand=(thread?:string)=>go({page:thread?"Inbox":"Overview",thread});
  if(compact && selected) return <Focused initial={selected} expand={expand}
    back={()=>void windowCommand("compact").then(()=>select(undefined)).catch(report)}/>;
  return <div className={"scroll overview "+(compact?"panel":"")}><div className="content stack">
    <div className="line"><div><h2>{compact?"Dispatch":"Mailbox summary"}</h2><small>{s.email}</small></div>
      {s.reader!=="none" && <button title="Sync now" onClick={()=>run("sync_mail")}><RefreshCw/></button>}
    </div>
    <small>{s.paused?"Paused":s.live?"Live":"Local capture"} · {s.sync}{s.lastSync?" · "+date(s.lastSync):""}</small>
    <div className="stats">{[[s.unread??"—","Unread"],[s.sentToday,s.live?"Sent today":"Sent / captured"],[s.reviewCount+s.pending,"To review"]].map(([n,label])=>
      <div key={label}><strong>{n}</strong><small>{label}</small></div>)}</div>
    <h3>Needs attention</h3>
    {s.sync==="Sync failed" && <button onClick={()=>void windowCommand("expand").then(()=>go({page:"Settings"})).catch(report)}>Check connection in Settings</button>}
    {reviews?.map(r=><button className="work-row" key={r.thread} onClick={()=>open(r.thread)}>
      <span>{r.subject || r.sender}<small>{r.state}</small></span><ChevronRight/></button>)}
    <WorkList open={open}/>
    <h3>Recent activity</h3>
    {activity?.slice(0,3).map((a,i)=><small key={i}>{a.action} · {a.detail}</small>)}
    {compact && <button className="primary promote" onClick={()=>void windowCommand("expand").then(()=>expand()).catch(report)}>Open Dispatch <ArrowUpRight/></button>}
  </div></div>;
}

function Schedule({id,plan}:{id:string;plan?:Plan}){
  const {run,busy,status}=useClient();
  const [when,setWhen]=useState("");
  const due=Date.parse(when);
  return <details><summary>{plan?"Reschedule":"Schedule delivery"}</summary>
    <div className="line"><input aria-label="Local delivery time" type="datetime-local" value={when} onChange={e=>setWhen(e.target.value)}/>
    <button disabled={busy || !(due>Date.now())} onClick={async()=>{
      if(status.live && !confirm("Schedule live delivery for "+new Date(due).toLocaleString()+"?"))return;
      if(await run(plan?"reschedule_email":"schedule_draft",{id,due,live:status.live},"Delivery scheduled"))setWhen("");
    }}>{status.live?"Schedule live":"Schedule capture"}</button></div>
    <small>Local time. Keep Dispatch running. More than an hour late returns to drafts.</small></details>;
}

export function Scheduled(){
  const plans=useRows<Plan>("list_scheduled",{});
  const {run,go}=useClient();
  return <div className="scroll"><div className="content stack">
    {plans?.length===0 && <p>Schedule delivery from a saved draft.</p>}
    {plans?.map(p=><section className="event stack" key={p.id}>
      <h2>{p.subject}</h2><p>{p.recipient} · {p.live?"Live":"Capture"} · {new Date(p.due).toLocaleString()}</p>
      <Schedule id={p.id} plan={p}/>
      <div className="line"><button onClick={()=>go({page:"Inbox",thread:p.thread})}>View message</button>
      <button onClick={()=>run("cancel_scheduled",{id:p.id},"Returned to drafts")}>Cancel and return to drafts</button></div>
    </section>)}</div></div>;
}

export function MessageActions({message:m}:{message:Message}){
  const {status,run,busy}=useClient();
  const [show,toggle]=useState(false);
  const [title,setTitle]=useState("");
  const [folder,setFolder]=useState("");
  const folders=useRows<Folder>("list_folders",{},show);
  if(m.state==="Draft")return <Schedule id={m.id}/>;
  if(m.direction!=="inbox")return null;
  const target=folders?.find(f=>f.name===folder);
  return <details onToggle={e=>toggle(e.currentTarget.open)}><summary>File or create task</summary>
    <div className="stack"><div className="line">
      <input aria-label="Task title" placeholder="Task title" maxLength={250} value={title} onChange={e=>setTitle(e.target.value)}/>
      <button disabled={busy||!title.trim()} onClick={async()=>{if(await run("create_todo",{id:m.id,title},"Added to tasks"))setTitle("")}}>Add task</button></div>
      {status.reader==="imap" && <>
        <div className="line"><select aria-label="Destination" value={folder} onChange={e=>setFolder(e.target.value)}>
          <option value="">Choose folder</option>{folders?.filter(f=>f.destination).map(f=><option key={f.name}>{f.name}</option>)}</select>
          <button onClick={()=>run("refresh_folders")}>Load folders</button></div>
        <div className="line">{["Read","Unread","Archive",...(target?.move?["Move"]:[]),...(target?.labels?["Label"]:[])].map(kind=>
          <button key={kind} disabled={busy} onClick={()=>run("organize",{id:m.id,kind,folder},"Provider updated")}>{kind}</button>)}</div>
      </>}
    </div></details>;
}

export function Folders(){
  const {run,status}=useClient();
  const folders=useRows<Folder>("list_folders",{});
  const [folder,choose]=useState("");
  const [offset,page]=useState(0);
  const [name,rename]=useState("");
  const rows=useRows<{subject:string;sender:string;read:boolean}>("browse_folder",{folder,offset},!!folder);
  return <div className="scroll"><div className="content stack">
    {status.reader!=="imap"?<p>Connect IMAP in Settings to manage provider folders.</p>:<>
    <div className="line"><button onClick={()=>run("refresh_folders")}>Refresh folders</button>
      <input aria-label="Folder name" value={name} placeholder="New folder" onChange={e=>rename(e.target.value)}/>
      <button disabled={!name.trim()} onClick={async()=>{if(await run("create_folder",{name}))rename("")}}>Create folder</button></div>
    <p>Open a folder to browse its latest headers. File messages from your Inbox.</p>
    <div className="line">{folders?.map(f=><button className={folder===f.name?"primary":""} key={f.name} onClick={()=>{page(0);choose(f.name)}}>{f.name}</button>)}</div>
    {rows?.map((r,i)=><div className="event" key={i}><strong>{!r.read && "● "}{r.subject}</strong><p>{r.sender}</p></div>)}
    {folder && <Pager offset={offset} count={rows?.length} setOffset={page}/>}</>}
  </div></div>;
}

type Policy={policy:Record<string,string>;targets:string[];version:number};
function Permissions({settings}:{settings:Policy}){
  const {run}=useClient();
  const [policy,set]=useState(settings.policy);
  const [targets,edit]=useState(settings.targets.join(", "));
  return <section className="event stack"><h2>Action permissions</h2>
    <p>Automatic filing changes your provider mailbox even in local capture. Compose and forward use approved addresses only. Live automatic delivery also requires automatic replies and no attached knowledge.</p>
    {Object.entries(policy).map(([kind,mode])=><label className="line" key={kind}>{kind==="Todo"?"Create task":kind}
      <select value={mode} onChange={e=>set({...policy,[kind]:e.target.value})}><option>Off</option><option>Review</option><option value="Auto">Automatic</option></select></label>)}
    <label>Approved recipients<input value={targets} onChange={e=>edit(e.target.value)} placeholder="Comma-separated email addresses"/></label>
    <button onClick={()=>run("set_permissions",{...policy,targets:targets.split(","),version:settings.version},"Permissions updated")}>Save permissions</button>
  </section>;
}

function DocumentText({name}:{name:string}){
  const [text,setText]=useState("");
  const {run}=useClient();
  return text ? <pre className="prose">{text}</pre> : <button onClick={async()=>{
    const doc=await run<{content:string}>("get_document",{name});
    if(doc)setText(doc.content);
  }}>View content</button>;
}

export function Knowledge(){
  const {run,report}=useClient();
  const docs=useRows<{name:string}>("list_documents",{});
  const settings=useRows<Policy>("list_permissions",{})?.[0];
  return <>{settings && <Permissions key={settings.version} settings={settings}/>}
    <section className="event stack"><h2>Mailbox knowledge</h2>
    <p>Relevant excerpts go to your configured AI. With documents attached, generated mail stays in drafts for review. Upload the same name to replace.</p>
    <input type="file" aria-label="Add knowledge document" accept=".md,.txt,.csv,.pdf" onChange={async e=>{
      const f=e.target.files?.[0]; e.target.value=""; if(!f)return;
      try {
        if(docs?.some(d=>d.name===f.name) && !confirm("Replace "+f.name+"?"))return;
        if(f.size>650000)throw new Error("Choose a file smaller than 650 KB.");
        const pdf=f.name.toLowerCase().endsWith(".pdf");
        const content=pdf?btoa(Array.from(new Uint8Array(await f.arrayBuffer()),b=>String.fromCharCode(b)).join("")):await f.text();
        await run("save_document",{name:f.name,content,pdf},"Knowledge updated");
      } catch(error){report(error)}
    }}/>
    {docs?.map(d=><details key={d.name+settings?.version}><summary>{d.name}</summary>
      <DocumentText name={d.name}/>
      <button onClick={()=>confirm("Remove "+d.name+"?")&&run("remove_document",{name:d.name})}>Remove document</button></details>)}
    </section></>;
}
