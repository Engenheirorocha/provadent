'use strict';
const cacheName='rocha-cnc-shell-v1';
const entry=new URL('./rocha-cnc-envio-mach3.html',self.location);
self.addEventListener('install',event=>{
 event.waitUntil(caches.open(cacheName).then(cache=>cache.add(new Request(entry,{cache:'reload'}))));
});
self.addEventListener('activate',event=>{
 event.waitUntil(Promise.all([self.clients.claim(),caches.keys().then(keys=>Promise.all(keys.filter(k=>k.startsWith('rocha-cnc-shell-')&&k!==cacheName).map(k=>caches.delete(k))))]));
});
self.addEventListener('fetch',event=>{
 const req=event.request,url=new URL(req.url);
 if(req.method!=='GET'||req.mode!=='navigate'||url.origin!==entry.origin||url.pathname!==entry.pathname)return;
 event.respondWith((async()=>{
  try{
   const fresh=await fetch(req,{cache:'no-store'});
   if(fresh.ok&&fresh.type==='basic'){
    try{const cache=await caches.open(cacheName);await cache.put(entry,fresh.clone())}catch{}
   }
   return fresh;
  }catch{
   return await caches.match(entry,{cacheName})||new Response('Sem conexão. Abra o Rocha CNC quando a internet voltar.',{status:503,headers:{'Content-Type':'text/plain; charset=utf-8'}});
  }
 })());
});
