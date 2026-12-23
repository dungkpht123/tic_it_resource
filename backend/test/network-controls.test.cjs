const {test} = require('node:test');
const assert = require('node:assert/strict');
const {defaultSettings,policyFor,policyView,minuteRates,recordAlerts}=require('../src/network-controls.ts');
const settings={...defaultSettings,uploadMbps:15,revision:5};
const pc={id:'1',networkRevision:2,uploadOverrideMbps:null,networkBlocked:true,status:'ONLINE'};
test('global cap, explicit cap, opt out and management exemption',()=>{
  assert.equal(policyFor(pc,settings,false).uploadMbps,15);
  assert.equal(policyFor({...pc,uploadOverrideMbps:9},settings,false).uploadMbps,9);
  assert.equal(policyFor({...pc,uploadOverrideMbps:0},settings,false).uploadMbps,0);
  const server=policyFor({...pc,uploadOverrideMbps:6},settings,true);
  assert.equal(server.uploadMbps,0);
  assert.equal(server.networkBlocked,false);
  assert.equal(policyFor(pc,defaultSettings,false).uploadMbps,0);
});
test('only a fresh matching acknowledgement confirms each control',()=>{
  const now=Date.now();
  const version=policyFor(pc,settings,false).version;
  const report={...pc,networkReport:{version,qosError:'Unsupported'},networkReportedAt:new Date(now)};
  assert.equal(policyView(pc,settings,false).blockState,'unconfirmed');
  assert.equal(policyView(report,settings,false).blockState,'applied');
  assert.equal(policyView(report,settings,false).qosState,'error');
  assert.equal(policyView(report,{...settings,revision:6},false).blockState,'pending');
  assert.equal(policyView(report,settings,false,now+90000).blockState,'stale');
  assert.equal(policyView({...report,status:'OFFLINE'},settings,false).blockState,'offline');
  assert.equal(policyView(report,settings,true).canBlock,false);
});
const readings=(interval=15000)=>Array.from({length:6},(_,i)=>({
  receivedAt:new Date(200000-i*interval),receivedBytes:BigInt(10000*interval),sentBytes:BigInt(500*interval)
}));
test('minute average uses actual duration and rejects gaps',()=>{
  for(const seconds of [15,16,20,21]) assert.deepEqual(minuteRates(readings(seconds*1000)),{download:80,upload:4});
  assert.equal(minuteRates(readings().slice(0,4)),null);
  assert.equal(minuteRates(readings(61000)),null);
});
test('alerts aggregate consecutive high minutes and stop after traffic returns to normal',async()=>{
  let samples=readings(),active=null;
  const events=[];
  const db={
    networkSettings:{findUnique:async()=>settings},
    networkSample:{findMany:async()=>samples},
    networkAlert:{
      findMany:async()=>active?[active]:[],
      updateMany:async()=>{active=null;},
      upsert:async({update,create})=>{if(active) Object.assign(active,update);else{active=create;events.push(create);}},
    },
  };
  await recordAlerts(db,'pc',new Date(200000));
  await recordAlerts(db,'pc',new Date(215000));
  assert.equal(events.length,1);
  assert.equal(active.direction,'download');
  samples=[];
  await recordAlerts(db,'pc',new Date(230000));
  assert.equal(active,null);
});
