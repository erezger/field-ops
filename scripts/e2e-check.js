const signalR=require(require('path').join(__dirname,'..','web','node_modules','@microsoft','signalr'));const B=process.env.API_URL||'http://localhost:5199';const A=process.env.AGENT_URL||'http://localhost:5300';
const J=(m,p,t,b)=>fetch(B+p,{method:m,headers:{'Content-Type':'application/json',...(t&&{Authorization:'Bearer '+t})},body:b?JSON.stringify(b):undefined});
const sleep=ms=>new Promise(r=>setTimeout(r,ms));let fails=0;
const ok=(n,c,x='')=>{console.log((c?'PASS ':'FAIL ')+n+(x?'  '+x:''));if(!c)fails++;};
const hub=async(tok,log,events)=>{const c=new signalR.HubConnectionBuilder().withUrl(B+'/hubs/events',{accessTokenFactory:()=>tok}).configureLogging(signalR.LogLevel.None).build();
 for(const e of events)c.on(e,(...a)=>log.push([e,...a]));await c.start();return c;};
(async()=>{
 const login=async(u,p)=>(await (await J('POST','/api/auth/login',null,{username:u,password:p})).json());
 const d=await login('dispatcher1','Disp@12345'),t1=await login('tech1','Tech@12345'),t2=await login('tech2','Tech@12345');
 ok('bad password -> 401',(await J('POST','/api/auth/login',null,{username:'tech1',password:'x'})).status===401);
 const dl=[],l1=[],l2=[];
 const hd=await hub(d.token,dl,['EventCreated','EventUpdated','NoteAdded','TechnicianStatusChanged']);
 const h1=await hub(t1.token,l1,['EventAssigned','EventUpdated','EventTransferredAway']);
 const h2=await hub(t2.token,l2,['EventAssigned','EventUpdated','EventTransferredAway']);
 // 1. source -> agent -> server -> dispatcher
 const ing=await fetch(A+'/ingest/manual-report',{method:'POST',headers:{'X-Source-Key':'dev-source-key-manual','Content-Type':'application/json'},body:JSON.stringify({title:'E2E event',priority:'High'})});
 ok('agent accepts event (202)',ing.status===202);
 await sleep(2500);
 const created=dl.find(x=>x[0]==='EventCreated');ok('dispatcher got EventCreated live',!!created);
 const id=created[1].id;
 ok('bad source key -> 401',(await fetch(A+'/ingest/manual-report',{method:'POST',headers:{'X-Source-Key':'bad','Content-Type':'application/json'},body:'{"title":"x"}'})).status===401);
 ok('invalid payload -> 400',(await fetch(A+'/ingest/manual-report',{method:'POST',headers:{'X-Source-Key':'dev-source-key-manual','Content-Type':'application/json'},body:'{}'})).status===400);
 // 2. technician sees available, claim request
 const av=await (await J('GET','/api/events/available',t1.token)).json();ok('technician sees free event',av.some(e=>e.id===id));
 ok('tech1 cannot see unassigned event in own list',!(await (await J('GET','/api/events',t1.token)).json()).some(e=>e.id===id));
 ok('claim request -> 200',(await J('POST',`/api/events/${id}/claim-request`,t1.token,{})).status===200);
 await sleep(500);ok('dispatcher got NoteAdded(ClaimRequest)',dl.some(x=>x[0]==='NoteAdded'&&x[1].kind==='ClaimRequest'));
 ok('dispatcher cannot call claim-request -> 403',(await J('POST',`/api/events/${id}/claim-request`,d.token,{})).status===403);
 // 3. assign, transfer
 ok('assign -> 200',(await J('POST',`/api/events/${id}/assign`,d.token,{technicianId:t1.userId})).status===200);
 await sleep(500);ok('tech1 got EventAssigned',l1.some(x=>x[0]==='EventAssigned'));
 ok('tech2 cannot assign -> 403',(await J('POST',`/api/events/${id}/assign`,t2.token,{technicianId:t2.userId})).status===403);
 ok('tech1 status InProgress',(await J('POST',`/api/events/${id}/status`,t1.token,{status:'InProgress'})).status===200);
 await sleep(500);ok('dispatcher alerted when technician changed status (TechnicianStatusChanged)',dl.some(x=>x[0]==='TechnicianStatusChanged'&&x[1].status==='InProgress'&&x[2]==='Tom Technician'));
 ok('tech1 note -> 200',(await J('POST',`/api/events/${id}/notes`,t1.token,{text:'On site'})).status===200);
 await sleep(500);ok('dispatcher got NoteAdded(Note)',dl.some(x=>x[0]==='NoteAdded'&&x[1].kind==='Note'));
 ok('tech2 note on foreign event -> 403',(await J('POST',`/api/events/${id}/notes`,t2.token,{text:'hack'})).status===403);
 ok('transfer -> 200',(await J('POST',`/api/events/${id}/transfer`,d.token,{technicianId:t2.userId})).status===200);
 await sleep(600);
 ok('old tech got EventTransferredAway',l1.some(x=>x[0]==='EventTransferredAway'));
 ok('new tech got EventAssigned',l2.some(x=>x[0]==='EventAssigned'));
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
 const hist=await (await J('GET',`/api/events/${id}/history`,d.token)).json();
 ok('history complete',hist.length===6,hist.map(h=>h.to).join('>'));
 ok('no token -> 401',(await J('GET','/api/events')).status===401);
 // 5. push
 const pk=await J('GET','/api/push/public-key',t1.token);ok('public key served',pk.status===200);
 ok('subscribe stored',(await J('POST','/api/push/subscribe',t1.token,{endpoint:'https://fcm.googleapis.com/fcm/send/fake-endpoint-123',p256dh:'BNcRdreALRFXTkOOUHK1EtK2wtaz5Ry4YfYCA_0QTpQtUbVlUls0VJXg7A8u-Ts1XbjhazAkj7I99e8QcYP7DkM',auth:'tBHItJI5svbpez7KI4CCXg'})).status===204);
 // 6. offline-technician push path doesn't break the request
 h1.stop();await sleep(300);
 const ing2=await fetch(A+'/ingest/manual-report',{method:'POST',headers:{'X-Source-Key':'dev-source-key-manual','Content-Type':'application/json'},body:JSON.stringify({title:'Push path'})});
 await sleep(6000);const ev2=(await (await J('GET','/api/events',d.token)).json()).find(e=>e.title==='Push path');
 ok('assign to offline tech succeeds even if push fails',(await J('POST',`/api/events/${ev2.id}/assign`,d.token,{technicianId:t1.userId})).status===200);
 const tech=await (await J('GET','/api/technicians',d.token)).json();
 ok('presence board: tech1 offline, tech2 online',tech.find(x=>x.id===t1.userId).online===false&&tech.find(x=>x.id===t2.userId).online===true);
 console.log(fails?`\n${fails} FAILED`:'\nALL PASSED');process.exit(fails?1:0);
})().catch(e=>{console.error(e);process.exit(2)});
