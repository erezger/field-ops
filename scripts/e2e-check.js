const signalR=require(require('path').join(__dirname,'..','web','node_modules','@microsoft','signalr'));const B=process.env.API_URL||'http://localhost:5199';const A=process.env.AGENT_URL||'http://localhost:5300';
const J=(m,p,t,b)=>fetch(B+p,{method:m,headers:{'Content-Type':'application/json',...(t&&{Authorization:'Bearer '+t})},body:b?JSON.stringify(b):undefined});
const sleep=ms=>new Promise(r=>setTimeout(r,ms));let fails=0;
const ok=(n,c,x='')=>{console.log((c?'PASS ':'FAIL ')+n+(x?'  '+x:''));if(!c)fails++;};
// realtime messages arrive asynchronously: poll (up to 15 s) instead of sleeping a fixed time
const okw=async(n,fn,ms=15000)=>{const t=Date.now();let v=false;while(!(v=!!fn())&&Date.now()-t<ms)await sleep(200);ok(n,v);};
const hub=async(tok,log,events)=>{const c=new signalR.HubConnectionBuilder().withUrl(B+'/hubs/events',{accessTokenFactory:()=>tok}).configureLogging(signalR.LogLevel.None).build();
 for(const e of events)c.on(e,(...a)=>log.push([e,...a]));await c.start();await c.invoke('Ready');return c;};
(async()=>{
 const login=async(u,p)=>(await (await J('POST','/api/auth/login',null,{username:u,password:p})).json());
 const d=await login('dispatcher1','Disp@12345'),t1=await login('tech1','Tech@12345'),t2=await login('tech2','Tech@12345');
 ok('bad password -> 401',(await J('POST','/api/auth/login',null,{username:'tech1',password:'x'})).status===401);
 const before=await (await J('GET','/api/technicians',d.token)).json();
 const wasOnline=id=>!!before.find(x=>x.id===id)?.online;   // technicians already logged in elsewhere
 const dl=[],l1=[],l2=[];
 const hd=await hub(d.token,dl,['EventCreated','EventUpdated','NoteAdded','TechnicianStatusChanged','PresenceChanged']);
 const h1=await hub(t1.token,l1,['EventAssigned','EventUpdated','EventTransferredAway','AvailableEventAdded','AvailableEventRemoved']);
 const h2=await hub(t2.token,l2,['EventAssigned','EventUpdated','EventTransferredAway','AvailableEventAdded','AvailableEventRemoved']);
 await sleep(600);
 for(const [name,u] of [['tech1',t1],['tech2',t2]]){ if(wasOnline(u.userId)){console.log('SKIP presence-online check for '+name+' (already online elsewhere)');continue;}
   await okw('dispatcher is told when '+name+' comes online (PresenceChanged)',()=>dl.some(x=>x[0]==='PresenceChanged'&&x[1]===u.userId&&x[2]===true)); }
 // 1. source -> agent -> server -> dispatcher
 const ing=await fetch(A+'/ingest/manual-report',{method:'POST',headers:{'X-Source-Key':'dev-source-key-manual','Content-Type':'application/json'},body:JSON.stringify({title:'E2E event',priority:'High'})});
 ok('agent accepts event (202)',ing.status===202);
 for(let i=0;i<150&&!dl.some(x=>x[0]==='EventCreated');i++)await sleep(200);   // up to 30 s: the first request after a cold start is slow
 const created=dl.find(x=>x[0]==='EventCreated');ok('dispatcher got EventCreated live',!!created);
 if(!created){console.log('cannot continue without the first event');process.exit(1);}
 const id=created[1].id;
 await sleep(300);await okw('every technician is told about the new free event (AvailableEventAdded)',()=>l1.some(x=>x[0]==='AvailableEventAdded'&&x[1].id===id)&&l2.some(x=>x[0]==='AvailableEventAdded'&&x[1].id===id));
 ok('bad source key -> 401',(await fetch(A+'/ingest/manual-report',{method:'POST',headers:{'X-Source-Key':'bad','Content-Type':'application/json'},body:'{"title":"x"}'})).status===401);
 ok('invalid payload -> 400',(await fetch(A+'/ingest/manual-report',{method:'POST',headers:{'X-Source-Key':'dev-source-key-manual','Content-Type':'application/json'},body:'{}'})).status===400);
 // 2. technician sees available, claim request
 const av=await (await J('GET','/api/events/available',t1.token)).json();ok('technician sees free event',av.some(e=>e.id===id));
 ok('tech1 cannot see unassigned event in own list',!(await (await J('GET','/api/events',t1.token)).json()).some(e=>e.id===id));
 ok('claim request -> 200',(await J('POST',`/api/events/${id}/claim-request`,t1.token,{})).status===200);
 await sleep(500);await okw('dispatcher got NoteAdded(ClaimRequest)',()=>dl.some(x=>x[0]==='NoteAdded'&&x[1].kind==='ClaimRequest'));
 ok('dispatcher cannot call claim-request -> 403',(await J('POST',`/api/events/${id}/claim-request`,d.token,{})).status===403);
 // 3. assign, transfer
 ok('assign -> 200',(await J('POST',`/api/events/${id}/assign`,d.token,{technicianId:t1.userId})).status===200);
 await sleep(500);await okw('tech1 got EventAssigned',()=>l1.some(x=>x[0]==='EventAssigned'));
 await okw('other technicians are told the event is no longer free (AvailableEventRemoved)',()=>l2.some(x=>x[0]==='AvailableEventRemoved'&&x[1]===id));
 ok('tech2 cannot assign -> 403',(await J('POST',`/api/events/${id}/assign`,t2.token,{technicianId:t2.userId})).status===403);
 ok('tech1 status InProgress',(await J('POST',`/api/events/${id}/status`,t1.token,{status:'InProgress'})).status===200);
 await sleep(500);await okw('dispatcher alerted when technician changed status (TechnicianStatusChanged)',()=>dl.some(x=>x[0]==='TechnicianStatusChanged'&&x[1].status==='InProgress'&&x[2]==='Tom Technician'));
 ok('tech1 note -> 200',(await J('POST',`/api/events/${id}/notes`,t1.token,{text:'On site'})).status===200);
 await sleep(500);await okw('dispatcher got NoteAdded(Note)',()=>dl.some(x=>x[0]==='NoteAdded'&&x[1].kind==='Note'));
 ok('tech2 note on foreign event -> 403',(await J('POST',`/api/events/${id}/notes`,t2.token,{text:'hack'})).status===403);
 ok('transfer -> 200',(await J('POST',`/api/events/${id}/transfer`,d.token,{technicianId:t2.userId})).status===200);
 await sleep(600);
 await okw('old tech got EventTransferredAway',()=>l1.some(x=>x[0]==='EventTransferredAway'));
 await okw('new tech got EventAssigned',()=>l2.some(x=>x[0]==='EventAssigned'));
 ok('tech1 list no longer has the event',!(await (await J('GET','/api/events',t1.token)).json()).some(e=>e.id===id));
 ok('tech2 list has event',(await (await J('GET','/api/events',t2.token)).json()).some(e=>e.id===id));
 ok('tech1 cannot change status now -> 403',(await J('POST',`/api/events/${id}/status`,t1.token,{status:'Closed'})).status===403);
 // 4. state machine via API
 ok('illegal InProgress? (Assigned->Closed) -> 409',(await J('POST',`/api/events/${id}/status`,t2.token,{status:'Closed'})).status===409);
 ok('tech2 Start/Close',(await J('POST',`/api/events/${id}/status`,t2.token,{status:'InProgress'})).status===200&&(await J('POST',`/api/events/${id}/status`,t2.token,{status:'Closed'})).status===200);
 ok('closed -> reopen 409',(await J('POST',`/api/events/${id}/status`,t2.token,{status:'InProgress'})).status===409);
 ok('note on closed event -> 409 (not 500)',(await J('POST',`/api/events/${id}/notes`,t2.token,{text:'late'})).status===409);
 // simulator (dispatcher-only demo tool that goes through the real Agent)
 ok('simulator: technician -> 403',(await J('POST','/api/dev/simulate-event',t1.token,{title:'x'})).status===403);
 ok('simulator: bad priority -> 400',(await J('POST','/api/dev/simulate-event',d.token,{title:'x',priority:'Huge'})).status===400);
 ok('simulator: missing title -> 400',(await J('POST','/api/dev/simulate-event',d.token,{source:'manual-report'})).status===400);
 ok('simulator: dispatcher -> 202',(await J('POST','/api/dev/simulate-event',d.token,{source:'manual-report',title:'Sim event',priority:'High'})).status===202);
 let simSeen=false;for(let i=0;i<30&&!simSeen;i++){await sleep(500);simSeen=(await (await J('GET','/api/events',d.token)).json()).some(e=>e.title==='Sim event');}
 ok('simulated event arrived through the Agent',simSeen);
 ok('simulator: sensor source -> 202',(await J('POST','/api/dev/simulate-event',d.token,{source:'sensor-grid',deviceId:'S-77',reading:'99C',priority:'Critical',location:'Eilat'})).status===202);
 // dispatcher controls: priority, close, cancel
 const ev3Id=await (async()=>{await fetch(A+'/ingest/manual-report',{method:'POST',headers:{'X-Source-Key':'dev-source-key-manual','Content-Type':'application/json'},body:JSON.stringify({title:'Priority/close test',priority:'Normal'})});for(let i=0;i<30;i++){const l=await (await J('GET','/api/events',d.token)).json();const e=l.find(x=>x.title==='Priority/close test');if(e)return e.id;await sleep(500);}})();
 ok('priority change by dispatcher -> 200',(await J('POST',`/api/events/${ev3Id}/priority`,d.token,{priority:'Critical'})).status===200);
 ok('priority change by technician -> 403',(await J('POST',`/api/events/${ev3Id}/priority`,t1.token,{priority:'Low'})).status===403);
 ok('invalid priority -> 400',(await J('POST',`/api/events/${ev3Id}/priority`,d.token,{priority:'Huge'})).status===400);
 ok('priority is stored',(await (await J('GET','/api/events',d.token)).json()).find(e=>e.id===ev3Id).priority==='Critical');
 await J('POST',`/api/events/${ev3Id}/assign`,d.token,{technicianId:t1.userId});
 await J('POST',`/api/events/${ev3Id}/status`,t1.token,{status:'InProgress'});
 await J('POST',`/api/events/${ev3Id}/status`,t1.token,{status:'WaitingForInfo'});
 ok('dispatcher closes an event that is waiting for info -> 200',(await J('POST',`/api/events/${ev3Id}/status`,d.token,{status:'Closed'})).status===200);
 await sleep(500);
 await okw('technician is told about the close (EventUpdated: Closed)',()=>l1.some(x=>x[0]==='EventUpdated'&&x[1].id===ev3Id&&x[1].status==='Closed'));
 ok('closed event left the dispatcher active list',!(await (await J('GET','/api/events',d.token)).json()).some(e=>e.id===ev3Id));
 // a free event that is cancelled disappears from every technician's available list
 await fetch(A+'/ingest/manual-report',{method:'POST',headers:{'X-Source-Key':'dev-source-key-manual','Content-Type':'application/json'},body:JSON.stringify({title:'Cancel me',priority:'Low'})});
 let cancelId;for(let i=0;i<30&&!cancelId;i++){await sleep(500);cancelId=(await (await J('GET','/api/events',d.token)).json()).find(e=>e.title==='Cancel me')?.id;}
 ok('dispatcher cancels a free event -> 200',(await J('POST',`/api/events/${cancelId}/status`,d.token,{status:'Cancelled'})).status===200);
 await sleep(500);
 await okw('technicians are told the cancelled event is gone',()=>l1.some(x=>x[0]==='AvailableEventRemoved'&&x[1]===cancelId)&&l2.some(x=>x[0]==='AvailableEventRemoved'&&x[1]===cancelId));
 ok('cancelled event is not in available list',!(await (await J('GET','/api/events/available',t1.token)).json()).some(e=>e.id===cancelId));
 // technicians are listed alphabetically
 const names=(await (await J('GET','/api/technicians',d.token)).json()).map(x=>x.displayName);
 ok('technician board is sorted by name',JSON.stringify(names)===JSON.stringify([...names].sort()));
 const hist=await (await J('GET',`/api/events/${id}/history`,d.token)).json();
 ok('history complete',hist.length===6,hist.map(h=>h.to).join('>'));
 ok('no token -> 401',(await J('GET','/api/events')).status===401);
 // 5. push
 const pk=await J('GET','/api/push/public-key',t1.token);ok('public key served',pk.status===200);
 ok('subscribe stored',(await J('POST','/api/push/subscribe',t1.token,{endpoint:'https://fcm.googleapis.com/fcm/send/fake-endpoint-123',p256dh:'BNcRdreALRFXTkOOUHK1EtK2wtaz5Ry4YfYCA_0QTpQtUbVlUls0VJXg7A8u-Ts1XbjhazAkj7I99e8QcYP7DkM',auth:'tBHItJI5svbpez7KI4CCXg'})).status===204);
 ok('unsubscribe by another user does not remove it (still 204)',(await J('POST','/api/push/unsubscribe',t2.token,{endpoint:'https://fcm.googleapis.com/fcm/send/fake-endpoint-123'})).status===204);
 // 6. offline-technician push path doesn't break the request
 h1.stop();await sleep(800);
 if(wasOnline(t1.userId)) console.log('SKIP presence-offline check for tech1 (still online elsewhere)');
 else await okw('dispatcher is told when a technician goes offline (PresenceChanged false)',()=>dl.some(x=>x[0]==='PresenceChanged'&&x[1]===t1.userId&&x[2]===false));
 const ing2=await fetch(A+'/ingest/manual-report',{method:'POST',headers:{'X-Source-Key':'dev-source-key-manual','Content-Type':'application/json'},body:JSON.stringify({title:'Push path'})});
 await sleep(6000);const ev2=(await (await J('GET','/api/events',d.token)).json()).find(e=>e.title==='Push path');
 ok('assign to offline tech succeeds even if push fails',(await J('POST',`/api/events/${ev2.id}/assign`,d.token,{technicianId:t1.userId})).status===200);
 const tech=await (await J('GET','/api/technicians',d.token)).json();
 ok('presence board reflects connections (tech1 as before, tech2 online)',tech.find(x=>x.id===t1.userId).online===wasOnline(t1.userId)&&tech.find(x=>x.id===t2.userId).online===true);
 console.log(fails?`\n${fails} FAILED`:'\nALL PASSED');process.exit(fails?1:0);
})().catch(e=>{console.error(e);process.exit(2)});
