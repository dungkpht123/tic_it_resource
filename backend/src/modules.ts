import { Module, Injectable, OnModuleInit, Controller, Get, Post, Delete, Body, Headers, UnauthorizedException, NotFoundException, BadRequestException, Param, Patch, UseGuards, ExecutionContext, CanActivate, createParamDecorator } from '@nestjs/common';
import { JwtModule, JwtService } from '@nestjs/jwt';
import { APP_GUARD } from '@nestjs/core';
import { PrismaClient, UserRole, RequestStatus, DeviceStatus } from '@prisma/client';
import { IsString, IsOptional, IsNumber, IsUUID, IsBoolean, IsArray, IsInt, Min, Max, MaxLength, ValidateIf } from 'class-validator';
import * as bcrypt from 'bcryptjs';
import { randomInt } from 'crypto';
import { Request } from 'express';
import { deviceLan } from './lan';
import { getSettings, policyFor, policyView, recordAlerts } from './network-controls';
const prisma = new PrismaClient();
@Injectable() class PrismaService extends PrismaClient implements OnModuleInit { async onModuleInit(){ await this.$connect(); await keepManagementServerOpen(); await ensureDefaultAllowedExtensions(); } }
@Injectable() class JwtAuthGuard implements CanActivate { constructor(private jwt: JwtService){} canActivate(ctx: ExecutionContext){ const req=ctx.switchToHttp().getRequest<Request>(); const h=req.headers.authorization; if(!h?.startsWith('Bearer ')) return false; try { (req as any).user=this.jwt.verify(h.slice(7)); return true; } catch { return false; } } }
const CurrentUser=createParamDecorator((_d,ctx)=>ctx.switchToHttp().getRequest().user);
class LoginDto { @IsString() username:string; @IsString() password:string; }
class HeartbeatDto {
 @IsString() deviceCode:string;
 @IsOptional() @IsString() ipAddress?:string;
 @IsOptional() @IsArray() lanNetworks?:unknown[];
}
class RegisterDto extends HeartbeatDto { @IsString() hostname:string; }
class NetworkDto { @IsString() deviceCode:string; @IsNumber() receivedBytes:number; @IsNumber() sentBytes:number; @IsOptional() @IsArray() apps?:any[]; }
class NetworkBatchDto { @IsString() deviceCode:string; @IsArray() samples:any[]; }
// Per-application bytes of one sample, [{name, rx, tx}]. Bounded and type-checked; undefined = old agent without the breakdown.
function cleanApps(list?:any[]){ if(!Array.isArray(list)) return undefined; const n=(v:any)=>Math.max(0,Math.floor(Number(v)||0)); const seen=new Set<string>(); const out:{name:string,rx:number,tx:number}[]=[]; for(const x of list.slice(0,50)){ const name=typeof x?.name==='string'?x.name.trim().slice(0,100):''; const key=name.toLowerCase(); if(!name||seen.has(key)) continue; seen.add(key); const row={name,rx:n(x.rx),tx:n(x.tx)}; if(row.rx+row.tx>0) out.push(row); } return out.sort((a,b)=>(b.rx+b.tx)-(a.rx+a.tx)); }
function appUsageRow(x:{appName:string,rxBytes:bigint,txBytes:bigint}){ return {name:x.appName,rxBytes:Number(x.rxBytes),txBytes:Number(x.txBytes)}; }
class NetworkPolicyDto { @IsBoolean() blocked:boolean; }
class AgentPolicyDto { @IsString() deviceCode:string; @IsOptional() @IsInt() networkProtocol?:number; }
class BandwidthDto {
 @IsInt() @Min(0) @Max(10000) uploadMbps:number;
 @IsInt() @Min(0) @Max(10000) alertDownloadMbps:number;
 @IsInt() @Min(0) @Max(10000) alertUploadMbps:number;
}
class DeviceSettingsDto {
 @IsString() @MaxLength(80) employeeLabel:string;
 @ValidateIf((_obj, value)=>value!==null) @IsInt() @Min(0) @Max(10000) uploadOverrideMbps:number|null;
}
class NetworkResultDto extends AgentPolicyDto {
 @IsString() @MaxLength(80) version:string;
 @IsBoolean() blockOk:boolean;
 @IsBoolean() qosOk:boolean;
 @IsOptional() @IsString() @MaxLength(240) blockError?:string;
 @IsOptional() @IsString() @MaxLength(240) qosError?:string;
}
class DecisionDto { @IsOptional() @IsString() note?:string; @IsOptional() @IsNumber() durationHours?:number; }
function randomDevicePassword(length=8){ const alphabet='ABCDEFGHJKLMNPQRSTUVWXYZ23456789'; let out=''; for(let i=0;i<length;i++) out+=alphabet[randomInt(alphabet.length)]; return out; }
const TZ_OFFSET_MS=8*3600000;
function localDayKey(d:Date){ return new Date(d.getTime()+TZ_OFFSET_MS).toISOString().slice(0,10); }
function localHour(d:Date){ return new Date(d.getTime()+TZ_OFFSET_MS).getUTCHours(); }
function startOfLocalDay(d=new Date()){ return new Date(localDayKey(d)+'T00:00:00+08:00'); }
function csvEnv(name:string){ return (process.env[name]||'').split(',').map(s=>s.trim()).filter(Boolean); }
function isManagementServer(d:{hostname?:string|null;deviceCode?:string|null;ipAddress?:string|null}){ const hosts=csvEnv('MANAGEMENT_SERVER_HOSTNAME').map(s=>s.toUpperCase()); const ips=csvEnv('MANAGEMENT_SERVER_IPS'); return hosts.includes((d.hostname||'').toUpperCase()) || hosts.includes((d.deviceCode||'').toUpperCase()) || (!!d.ipAddress && ips.includes(d.ipAddress)) || deviceLan(d).lanNetworks.some(lan=>ips.includes(lan.ip)); }
// Extensions the agent lets through without a password. Seeded once (when the table is empty) with the list the agent had built in.
const DEFAULT_ALLOWED_EXTENSIONS=['.jpg','.jpeg','.jpe','.jfif','.png','.gif','.webp','.bmp','.dib','.svg','.ico','.tif','.tiff','.heic','.heif','.avif','.psd','.docx'];
async function ensureDefaultAllowedExtensions(){ if(await prisma.allowedExtension.count()) return; await prisma.allowedExtension.createMany({data:DEFAULT_ALLOWED_EXTENSIONS.map(extension=>({extension,createdBy:'system'})),skipDuplicates:true}); }
async function allowedExtensionList(){ return (await prisma.allowedExtension.findMany({select:{extension:true},orderBy:{extension:'asc'}})).map(x=>x.extension); }
function normalizeExtension(raw:string){ const ext='.'+String(raw||'').trim().toLowerCase().replace(/^\.+/,''); if(!/^\.[a-z0-9]{1,15}$/.test(ext)) throw new BadRequestException('Đuôi file không hợp lệ (ví dụ: .docx)'); return ext; }
// Agents heartbeat every 15s; nothing else ever flips a device to OFFLINE, so an uninstalled or powered-off PC stayed ONLINE forever.
const OFFLINE_AFTER_MS=90000;
async function markStaleDevicesOffline(){ await prisma.device.updateMany({where:{status:DeviceStatus.ONLINE,OR:[{lastSeenAt:null},{lastSeenAt:{lt:new Date(Date.now()-OFFLINE_AFTER_MS)}}]},data:{status:DeviceStatus.OFFLINE}}); }
async function keepManagementServerOpen(){ const hosts=csvEnv('MANAGEMENT_SERVER_HOSTNAME'); const ips=csvEnv('MANAGEMENT_SERVER_IPS'); if(!hosts.length && !ips.length) return; await prisma.device.updateMany({where:{networkBlocked:true,OR:[...hosts.map(hostname=>({hostname:{equals:hostname,mode:'insensitive' as const}})),...hosts.map(deviceCode=>({deviceCode:{equals:deviceCode,mode:'insensitive' as const}})),...(ips.length?[{ipAddress:{in:ips}}]:[])]},data:{networkBlocked:false}}); }
@Controller('health') class HealthController { @Get() health(){ return { status:'ok', service:'IT Resource Management API', time:new Date().toISOString() }; } }
@Controller('auth') class AuthController { constructor(private jwt:JwtService){} @Post('login') async login(@Body() dto:LoginDto){ const user=await prisma.user.findUnique({where:{username:dto.username}}); if(!user || !(await bcrypt.compare(dto.password,user.passwordHash))) throw new UnauthorizedException('Invalid credentials'); const token=this.jwt.sign({sub:user.id,username:user.username,role:user.role}); await prisma.auditLog.create({data:{actor:user.username,action:'LOGIN',targetType:'USER',targetId:user.id}}); return {accessToken:token,user:{id:user.id,username:user.username,fullName:user.fullName,role:user.role}}; } }
@Controller('agent') class AgentController {
 @Post('register') async register(@Headers('x-agent-key') key:string,@Body() dto:RegisterDto){
  this.checkKey(key);
  const data={hostname:dto.hostname,...deviceLan(dto),status:DeviceStatus.ONLINE,lastSeenAt:new Date()};
  const device=await prisma.device.upsert({where:{deviceCode:dto.deviceCode},update:data,create:{deviceCode:dto.deviceCode,...data}});
  return {deviceId:device.id,deviceCode:device.deviceCode,registered:true};
 }
 @Post('heartbeat') async heartbeat(@Headers('x-agent-key') key:string,@Body() dto:HeartbeatDto){
  this.checkKey(key);
  const lan=dto.lanNetworks!=null || dto.ipAddress!=null ? deviceLan(dto) : {};
  const d=await prisma.device.update({where:{deviceCode:dto.deviceCode},data:{status:DeviceStatus.ONLINE,lastSeenAt:new Date(),...lan}}).catch(()=>null);
  if(!d) throw new NotFoundException('Device not registered');
  return {ok:true,serverTime:new Date().toISOString()};
 }
 @Post('network') async network(@Headers('x-agent-key') key:string,@Body() dto:NetworkDto){ this.checkKey(key); const d=await prisma.device.findUnique({where:{deviceCode:dto.deviceCode}}); if(!d) throw new NotFoundException('Device not registered'); const prev=await prisma.networkSample.findFirst({where:{deviceId:d.id},orderBy:{receivedAt:'desc'},select:{receivedAt:true}}); const now=new Date(); await prisma.networkSample.create({data:{deviceId:d.id,receivedAt:now,receivedBytes:BigInt(Math.max(0,dto.receivedBytes)),sentBytes:BigInt(Math.max(0,dto.sentBytes))}});
  const apps=cleanApps(dto.apps); if(apps){ const sec=prev?Math.max(1,(now.getTime()-prev.receivedAt.getTime())/1000):15; const day=localDayKey(now);
   await prisma.$transaction([...apps.map(a=>prisma.appNetworkUsage.upsert({where:{deviceId_day_appName:{deviceId:d.id,day,appName:a.name}},create:{deviceId:d.id,day,appName:a.name,rxBytes:BigInt(a.rx),txBytes:BigInt(a.tx)},update:{rxBytes:{increment:BigInt(a.rx)},txBytes:{increment:BigInt(a.tx)}}})),
    prisma.device.update({where:{id:d.id},data:{currentApps:apps.slice(0,10).map(a=>({name:a.name,rxPerSec:Math.round(a.rx/sec),txPerSec:Math.round(a.tx/sec)}))}})]); }
  // A failed alert must never cause a delivered network sample to be sent twice.
  try { await recordAlerts(prisma,d.id,now); } catch(error) { console.error('Network alert calculation failed',error); }
  return {ok:true}; }
 // Samples measured while the agent could not reach the server (cable unplugged, hotspot, server down), sent oldest
 // first once it can, together with the current one. Each carries its age, not a timestamp, so a wrong clock on the PC
 // cannot misplace it; an age of 30 s or less is the live sample.
 @Post('network/batch') async networkBatch(@Headers('x-agent-key') key:string,@Body() dto:NetworkBatchDto){ this.checkKey(key);
  const d=await prisma.device.findUnique({where:{deviceCode:dto.deviceCode}}); if(!d) throw new NotFoundException('Device not registered');
  const now=Date.now(); const num=(v:any)=>Math.max(0,Math.floor(Number(v)||0));
  const rows=dto.samples.slice(0,200).map((x:any)=>({age:num(x?.ageSeconds),seconds:Math.max(1,num(x?.seconds)),rx:num(x?.receivedBytes),tx:num(x?.sentBytes),apps:cleanApps(x?.apps)||[]})).filter(x=>x.age<=14*86400);
  if(!rows.length) return {ok:true,accepted:0};
  const at=(x:{age:number})=>new Date(x.age<=30?now:now-x.age*1000);
  await prisma.networkSample.createMany({data:rows.map(x=>({deviceId:d.id,receivedAt:at(x),receivedBytes:BigInt(x.rx),sentBytes:BigInt(x.tx)}))});
  const usage=new Map<string,{day:string,name:string,rx:number,tx:number}>();
  for(const x of rows){ const day=localDayKey(at(x)); for(const a of x.apps){ const u=usage.get(day+'|'+a.name)||{day,name:a.name,rx:0,tx:0}; u.rx+=a.rx; u.tx+=a.tx; usage.set(day+'|'+a.name,u); } }
  const ops:any[]=[...usage.values()].map(u=>prisma.appNetworkUsage.upsert({where:{deviceId_day_appName:{deviceId:d.id,day:u.day,appName:u.name}},create:{deviceId:d.id,day:u.day,appName:u.name,rxBytes:BigInt(u.rx),txBytes:BigInt(u.tx)},update:{rxBytes:{increment:BigInt(u.rx)},txBytes:{increment:BigInt(u.tx)}}}));
  const live=rows.reduce((a,b)=>b.age<a.age?b:a);
  if(live.age<=30) ops.push(prisma.device.update({where:{id:d.id},data:{currentApps:live.apps.slice(0,10).map(a=>({name:a.name,rxPerSec:Math.round(a.rx/live.seconds),txPerSec:Math.round(a.tx/live.seconds)}))}}));
  if(ops.length) await prisma.$transaction(ops);
  // Alerts read the last minute of samples, so a backlog arriving at once would look like a burst: only live rounds count.
  if(rows.every(x=>x.age<=30 && x.seconds<=60)) { try { await recordAlerts(prisma,d.id,new Date(now)); } catch(error) { console.error('Network alert calculation failed',error); } }
  return {ok:true,accepted:rows.length}; }
 @Post('policy') async policy(@Headers('x-agent-key') key:string,@Body() dto:AgentPolicyDto){
  this.checkKey(key);
  const d=await prisma.device.findUnique({where:{deviceCode:dto.deviceCode}});
  if(!d) throw new NotFoundException('Device not registered');
  const server=isManagementServer(d);
  // Do not hand new block commands to old clients that delete routes.
  const allowedExtensions=await allowedExtensionList();
  if(dto.networkProtocol!==2) return {networkBlocked:!server && d.networkBlocked && !d.networkReport,allowedExtensions};
  const settings=await getSettings(prisma);
  return {...policyFor(d,settings,server),isManagementServer:server,allowedExtensions};
 }
 @Post('network-result') async result(@Headers('x-agent-key') key:string,@Body() dto:NetworkResultDto){
  this.checkKey(key);
  const d=await prisma.device.findUnique({where:{deviceCode:dto.deviceCode}});
  if(!d) throw new NotFoundException('Device not registered');
  const target=policyFor(d,await getSettings(prisma),isManagementServer(d));
  if(target.version!==dto.version) return {accepted:false};
  const networkReport={
   version:dto.version,
   blockError:dto.blockOk ? null : dto.blockError || 'Không xác nhận được tường lửa',
   qosError:dto.qosOk ? null : dto.qosError || 'Không xác nhận được QoS',
  };
  const updated=await prisma.device.updateMany({where:{id:d.id,networkRevision:d.networkRevision},
   data:{networkReport,networkReportedAt:new Date()}});
  return {accepted:updated.count===1};
 }
 private checkKey(key:string){ if(!key || key!==process.env.AGENT_ENROLLMENT_KEY) throw new UnauthorizedException('Invalid agent key'); }
}
@UseGuards(JwtAuthGuard) @Controller('devices') class DevicesController { @Get() async list(){ await keepManagementServerOpen(); await markStaleDevicesOffline(); const now=Date.now(); const rows=await prisma.device.findMany({orderBy:{lastSeenAt:'desc'},include:{_count:{select:{networkSamples:true}}}}); return rows.map(d=>{ const expired=!!d.unlockPasswordExpiresAt && d.unlockPasswordExpiresAt.getTime()<=now; const server=isManagementServer(d); return {id:d.id,deviceCode:d.deviceCode,hostname:d.hostname,employeeLabel:d.employeeLabel,...deviceLan(d),lastSeenAt:d.lastSeenAt,status:d.status,unlockPasswordExpiresAt:d.unlockPasswordExpiresAt,unlockPasswordSetAt:d.unlockPasswordSetAt,hasUnlockPassword:!!d.unlockPasswordHash && !expired,passwordExpired:!!d.unlockPasswordHash && expired,passwordUsed:!d.unlockPasswordHash && !!d.unlockPasswordUsedAt,unlockPasswordUsedAt:d.unlockPasswordUsedAt,networkSamples:undefined,receivedSamples:d._count.networkSamples,isManagementServer:server,networkBlocked:server?false:d.networkBlocked}; }); }
 @Patch(':id/network') async setNetwork(@Param('id') id:string,@Body() dto:NetworkPolicyDto,@CurrentUser() actor:any){
  const current=await prisma.device.findUnique({where:{id}});
  if(!current) throw new NotFoundException('Device not found');
  if(dto.blocked && isManagementServer(current)) throw new BadRequestException('Không được chặn máy chủ IT');
  if(dto.blocked && (!current.networkReportedAt || Date.now()-current.networkReportedAt.getTime()>=90000))
   throw new BadRequestException('Cần Agent 1.2.18 trở lên đang kết nối để chặn mạng');
  const [row]=await prisma.$transaction([
   prisma.device.update({where:{id},data:{networkBlocked:dto.blocked,networkRevision:{increment:1}}}),
   prisma.auditLog.create({data:{actor:actor.username,action:dto.blocked?'BLOCK_DEVICE_NETWORK':'UNBLOCK_DEVICE_NETWORK',targetType:'DEVICE',targetId:id,details:{hostname:current.hostname,blocked:dto.blocked}}})
  ]);
  return {ok:true,id:row.id,hostname:row.hostname,networkBlocked:row.networkBlocked};
 }
 @Patch(':id/network-settings') async updateNetworkSettings(@Param('id') id:string,@Body() dto:DeviceSettingsDto,@CurrentUser() actor:any){
  const current=await prisma.device.findUnique({where:{id}});
  if(!current) throw new NotFoundException('Device not found');
  if(isManagementServer(current) && dto.uploadOverrideMbps!==null) throw new BadRequestException('Máy chủ IT luôn được miễn giới hạn');
  const employeeLabel=dto.employeeLabel.trim()||null;
  const changed=current.uploadOverrideMbps!==dto.uploadOverrideMbps;
  await prisma.$transaction([
   prisma.device.update({where:{id},data:{employeeLabel,uploadOverrideMbps:dto.uploadOverrideMbps,
    ...(changed?{networkRevision:{increment:1}}:{})}}),
   prisma.auditLog.create({data:{actor:actor.username,action:'DEVICE_NETWORK_SETTINGS',targetType:'DEVICE',targetId:id,
    details:{hostname:current.hostname,employeeLabel,uploadOverrideMbps:dto.uploadOverrideMbps}}}),
  ]);
  return {ok:true};
 }
 @Patch(':id/unlock-password') async setPassword(@Param('id') id:string,@CurrentUser() actor:any){ const password=randomDevicePassword(); const hash=await bcrypt.hash(password,12); const setAt=new Date(); const expiresAt=new Date(setAt.getTime()+5*3600000); const row=await prisma.device.update({where:{id},data:{unlockPasswordHash:hash,unlockPasswordSetAt:setAt,unlockPasswordExpiresAt:expiresAt,unlockPasswordUsedAt:null}}); await prisma.auditLog.create({data:{actor:actor.username,action:'SET_DEVICE_UNLOCK_PASSWORD',targetType:'DEVICE',targetId:id,details:{hostname:row.hostname,expiresAt:expiresAt.toISOString()}}}); return {ok:true,id:row.id,hostname:row.hostname,hasUnlockPassword:true,password,unlockPasswordSetAt:row.unlockPasswordSetAt,unlockPasswordExpiresAt:row.unlockPasswordExpiresAt}; } @Get(':id/network') async network(@Param('id') id:string){ const rows=await prisma.networkSample.findMany({where:{deviceId:id},orderBy:{receivedAt:'desc'},take:50}); return rows.map(x=>({...x,receivedBytes:Number(x.receivedBytes),sentBytes:Number(x.sentBytes)})); } }
@UseGuards(JwtAuthGuard) @Controller('network') class NetworkController {
 @Get('controls') async controls(){
  const [settings,alerts]=await Promise.all([
   getSettings(prisma),
   prisma.networkAlert.findMany({
    where:{lastSeenAt:{gte:new Date(Date.now()-86400000)}},
    include:{device:{select:{hostname:true,employeeLabel:true}}},orderBy:{lastSeenAt:'desc'},take:200,
   })
  ]);
  return {settings,alerts:alerts.map(({activeKey,...a})=>({...a,active:!!activeKey && Date.now()-a.lastSeenAt.getTime()<60000}))};
 }
 @Patch('controls') async saveControls(@Body() dto:BandwidthDto,@CurrentUser() actor:any){
  const {uploadMbps,alertDownloadMbps,alertUploadMbps}=dto;
  const data={uploadMbps,alertDownloadMbps,alertUploadMbps};
  const previous=await getSettings(prisma);
  const changed=previous.uploadMbps!==uploadMbps;
  const [settings]=await prisma.$transaction([
   prisma.networkSettings.upsert({where:{id:1},create:{id:1,...data,revision:changed?1:0},
    update:{...data,...(changed?{revision:{increment:1}}:{})}}),
   prisma.networkAlert.updateMany({where:{activeKey:{not:null},OR:[
    {direction:'download',thresholdMbps:{not:alertDownloadMbps}},
    {direction:'upload',thresholdMbps:{not:alertUploadMbps}},
   ]},data:{activeKey:null}}),
   prisma.auditLog.create({data:{actor:actor.username,action:'NETWORK_DEFAULTS',targetType:'NETWORK',details:data}}),
  ]);
  return settings;
 }
 @Get() async list(){ const settings=await getSettings(prisma); await keepManagementServerOpen(); await markStaleDevicesOffline(); const start=startOfLocalDay(); const devices=await prisma.device.findMany({orderBy:{lastSeenAt:'desc'}}); const rows:any[]=[]; for(const d of devices){ const samples=await prisma.networkSample.findMany({where:{deviceId:d.id},orderBy:{receivedAt:'desc'},take:2}); const today=await prisma.networkSample.aggregate({where:{deviceId:d.id,receivedAt:{gte:start}},_sum:{receivedBytes:true,sentBytes:true}}); const latest=samples[0]; const prev=samples[1]; const intervalSec=latest&&prev?Math.max(1,(latest.receivedAt.getTime()-prev.receivedAt.getTime())/1000):15; const server=isManagementServer(d); rows.push({id:d.id,hostname:d.hostname,employeeLabel:d.employeeLabel,...deviceLan(d),status:d.status,lastSeenAt:d.lastSeenAt,isManagementServer:server,...policyView(d,settings,server),lastSampleAt:latest?.receivedAt||null,currentRxBytes:latest?Number(latest.receivedBytes):0,currentTxBytes:latest?Number(latest.sentBytes):0,rxBytesPerSec:latest?Number(latest.receivedBytes)/intervalSec:0,txBytesPerSec:latest?Number(latest.sentBytes)/intervalSec:0,todayRxBytes:Number(today._sum.receivedBytes||0),todayTxBytes:Number(today._sum.sentBytes||0),currentApps:(d.currentApps as any[])||[]}); } return rows; }
 // Company-wide app ranking for today: bytes summed over all devices, with how many devices used it and which used it most.
 @Get('apps') async apps(){ const rows=await prisma.appNetworkUsage.findMany({where:{day:localDayKey(new Date())},include:{device:{select:{hostname:true}}}}); const map=new Map<string,{name:string,rxBytes:number,txBytes:number,devices:number,topDevice:string,topBytes:number}>(); for(const r of rows){ const key=r.appName.toLowerCase(); const bytes=Number(r.rxBytes)+Number(r.txBytes); const cur=map.get(key)||{name:r.appName,rxBytes:0,txBytes:0,devices:0,topDevice:'',topBytes:-1}; cur.rxBytes+=Number(r.rxBytes); cur.txBytes+=Number(r.txBytes); cur.devices++; if(bytes>cur.topBytes){cur.topBytes=bytes; cur.topDevice=r.device.hostname;} map.set(key,cur); } return [...map.values()].sort((a,b)=>(b.rxBytes+b.txBytes)-(a.rxBytes+a.txBytes)).slice(0,20).map(({topBytes,...x})=>x); } @Get(':id/detail') async detail(@Param('id') id:string){ const device=await prisma.device.findUnique({where:{id}}); if(!device) throw new NotFoundException('Device not found'); const days=14; const from=new Date(startOfLocalDay().getTime()-(days-1)*86400000); const samples=await prisma.networkSample.findMany({where:{deviceId:id,receivedAt:{gte:from}},select:{receivedAt:true,receivedBytes:true,sentBytes:true}}); const dayMap=new Map<string,{rxBytes:number,txBytes:number}>(); const hourMap=new Map<number,{rxBytes:number,txBytes:number}>(); const todayKey=localDayKey(new Date()); for(let i=0;i<days;i++) dayMap.set(localDayKey(new Date(from.getTime()+i*86400000)),{rxBytes:0,txBytes:0}); for(let h=0;h<24;h++) hourMap.set(h,{rxBytes:0,txBytes:0}); for(const s of samples){ const key=localDayKey(s.receivedAt); const day=dayMap.get(key)||{rxBytes:0,txBytes:0}; day.rxBytes+=Number(s.receivedBytes); day.txBytes+=Number(s.sentBytes); dayMap.set(key,day); if(key===todayKey){ const hour=localHour(s.receivedAt); const row=hourMap.get(hour)!; row.rxBytes+=Number(s.receivedBytes); row.txBytes+=Number(s.sentBytes); } } return {id:device.id,hostname:device.hostname,employeeLabel:device.employeeLabel,...deviceLan(device),status:device.status,...policyView(device,await getSettings(prisma),isManagementServer(device)),currentHour:localHour(new Date()),currentApps:(device.currentApps as any[])||[],appsToday:(await prisma.appNetworkUsage.findMany({where:{deviceId:id,day:todayKey}})).map(appUsageRow).sort((a,b)=>(b.rxBytes+b.txBytes)-(a.rxBytes+a.txBytes)).slice(0,20),days:[...dayMap.entries()].map(([date,v])=>({date,...v})),hours:[...hourMap.entries()].map(([hour,v])=>({hour,...v}))}; } @Get(':id/samples') async samples(@Param('id') id:string){ const rows=await prisma.networkSample.findMany({where:{deviceId:id},orderBy:{receivedAt:'desc'},take:40}); return rows.map(x=>({...x,receivedBytes:Number(x.receivedBytes),sentBytes:Number(x.sentBytes)})); } }
class AllowedExtensionDto { @IsString() extension:string; }
@UseGuards(JwtAuthGuard) @Controller('allowed-extensions') class AllowedExtensionsController {
 @Get() list(){ return prisma.allowedExtension.findMany({orderBy:{extension:'asc'}}); }
 @Post() async add(@Body() dto:AllowedExtensionDto,@CurrentUser() actor:any){ const extension=normalizeExtension(dto.extension); if(await prisma.allowedExtension.findUnique({where:{extension}})) throw new BadRequestException(`Đuôi ${extension} đã có trong danh sách`); const row=await prisma.allowedExtension.create({data:{extension,createdBy:actor.username}}); await prisma.auditLog.create({data:{actor:actor.username,action:'ALLOW_FILE_EXTENSION',targetType:'FILE_EXTENSION',targetId:row.id,details:{extension}}}); return row; }
 @Delete(':id') async remove(@Param('id') id:string,@CurrentUser() actor:any){ const row=await prisma.allowedExtension.findUnique({where:{id}}); if(!row) throw new NotFoundException('Extension not found'); await prisma.allowedExtension.delete({where:{id}}); await prisma.auditLog.create({data:{actor:actor.username,action:'BLOCK_FILE_EXTENSION',targetType:'FILE_EXTENSION',targetId:id,details:{extension:row.extension}}}); return {ok:true}; }
}
@UseGuards(JwtAuthGuard) @Controller('audit') class AuditController { @Get() list(){return prisma.auditLog.findMany({orderBy:{createdAt:'desc'},take:100});} }


class DownloadEventDto {
 @IsString() deviceCode:string;
 events: Array<{fileName:string;filePath?:string;sourceApp?:string;sourceConfidence?:string;fileExtension?:string;fileSize?:number;sha256?:string;detectionMethod?:string;detectedAt?:string}>;
}
class ApplicationRequestDto { @IsString() deviceCode:string; @IsString() requesterUsername:string; @IsString() applicationName:string; @IsString() reason:string; @IsOptional() @IsString() publisher?:string; @IsOptional() @IsString() version?:string; @IsOptional() @IsString() sha256?:string; }
@Controller('agent/download-events') class AgentDownloadsController {
 @Post('batch') async ingest(@Headers('x-agent-key') key:string,@Body() dto:DownloadEventDto){
  if(!key || key!==process.env.AGENT_ENROLLMENT_KEY) throw new UnauthorizedException('Invalid agent key');
  const device=await prisma.device.findUnique({where:{deviceCode:dto.deviceCode}});
  if(!device) throw new NotFoundException('Device not registered');
  let accepted=0;
  for(const e of (dto.events||[]).slice(0,200)){
   if(!e.fileName || e.fileName.length>512) continue;
   await prisma.downloadEvent.create({data:{deviceId:device.id,fileName:e.fileName,filePath:e.filePath?.slice(0,1500),sourceApp:(e.sourceApp||'Unknown').slice(0,100),sourceConfidence:e.sourceConfidence||'low',fileExtension:e.fileExtension?.slice(0,30),fileSize:e.fileSize && e.fileSize>=0?BigInt(Math.floor(e.fileSize)):null,sha256:e.sha256?.slice(0,64),detectionMethod:e.detectionMethod||'filesystem',detectedAt:e.detectedAt?new Date(e.detectedAt):new Date()}}); accepted++;
  }
  return {ok:true,accepted};
 }
}
@UseGuards(JwtAuthGuard) @Controller('downloads') class DownloadsController {
 // The agent records each held download as a FileAccessRequest (it never posts download events), so that is the history.
 @Get() async list(){const rows=await prisma.fileAccessRequest.findMany({include:{device:{select:{hostname:true,deviceCode:true}}},orderBy:{requestedAt:'desc'},take:500});return rows.map(serializeFileRequest);}
 @Get('statistics') async stats(){const total=await prisma.downloadEvent.count();const sources=await prisma.downloadEvent.groupBy({by:['sourceApp'],_count:{_all:true},orderBy:{_count:{sourceApp:'desc'}}});return {total,sources:sources.map(x=>({sourceApp:x.sourceApp,count:x._count._all}))};}
}
@UseGuards(JwtAuthGuard) @Controller('application-control') class ApplicationControlController {
 @Get('applications') async apps(){return prisma.applicationCatalog.findMany({include:{rules:true},orderBy:{appName:'asc'}});}
 @Post('applications') async create(@Body() dto:any,@CurrentUser() actor:any){const row=await prisma.applicationCatalog.create({data:{appName:String(dto.appName),publisher:dto.publisher||null,category:dto.category||'Other'}});await prisma.auditLog.create({data:{actor:actor.username,action:'CREATE_APPLICATION',targetType:'APPLICATION',targetId:row.id}});return row;}
 @Get('requests') async requests(){return prisma.applicationRequest.findMany({include:{device:true,requester:true},orderBy:{requestedAt:'desc'}});}
 @Post('requests') async request(@Body() dto:ApplicationRequestDto){const device=await prisma.device.findUnique({where:{deviceCode:dto.deviceCode}});const user=await prisma.user.findUnique({where:{username:dto.requesterUsername}});if(!device||!user)throw new NotFoundException('Device or requester not found');return prisma.applicationRequest.create({data:{deviceId:device.id,requesterId:user.id,applicationName:dto.applicationName,reason:dto.reason,publisher:dto.publisher,version:dto.version,sha256:dto.sha256}});}
 @Patch('requests/:id/approve') async approve(@Param('id') id:string,@Body() dto:DecisionDto,@CurrentUser() actor:any){const row=await prisma.applicationRequest.update({where:{id},data:{status:RequestStatus.APPROVED,approverId:actor.sub,decidedAt:new Date(),decisionNote:dto.note||null,expiresAt:dto.durationHours?new Date(Date.now()+dto.durationHours*3600000):null}});await prisma.auditLog.create({data:{actor:actor.username,action:'APPROVE_APPLICATION_REQUEST',targetType:'APPLICATION_REQUEST',targetId:id}});return row;}
 @Patch('requests/:id/reject') async reject(@Param('id') id:string,@Body() dto:DecisionDto,@CurrentUser() actor:any){return prisma.applicationRequest.update({where:{id},data:{status:RequestStatus.REJECTED,approverId:actor.sub,decidedAt:new Date(),decisionNote:dto.note||null}});}
}

class FileAccessCreateDto {
 @IsString() deviceCode:string;
 @IsString() fileName:string;
 @IsString() originalPath:string;
 @IsOptional() @IsString() quarantinePath?:string;
 @IsOptional() @IsString() sha256?:string;
 @IsOptional() @IsNumber() fileSize?:number;
 @IsOptional() @IsString() sourceApp?:string;
 @IsOptional() @IsString() reason?:string;
}
class FileUnlockDto { @IsOptional() @IsString() username?:string; @IsString() password:string; @IsOptional() @IsArray() @IsString({each:true}) requestIds?:string[]; }
function checkAgentKey(key:string){ if(!key || key!==process.env.AGENT_ENROLLMENT_KEY) throw new UnauthorizedException('Invalid agent key'); }
function serializeFileRequest(row:any){ return {...row, fileSize: row.fileSize===null||row.fileSize===undefined?null:Number(row.fileSize)}; }

@Controller('agent/file-requests') class AgentFileRequestsController {
 @Post() async create(@Headers('x-agent-key') key:string,@Body() dto:FileAccessCreateDto){
  checkAgentKey(key);
  const device=await prisma.device.findUnique({where:{deviceCode:dto.deviceCode}});
  if(!device) throw new NotFoundException('Device not registered');
  const existing=await prisma.fileAccessRequest.findFirst({where:{deviceId:device.id,originalPath:dto.originalPath,status:RequestStatus.PENDING}});
  if(existing) return serializeFileRequest(existing);
  const row=await prisma.fileAccessRequest.create({data:{deviceId:device.id,fileName:dto.fileName.slice(0,512),originalPath:dto.originalPath.slice(0,1500),quarantinePath:dto.quarantinePath?.slice(0,1500),sha256:dto.sha256?.slice(0,64),fileSize:dto.fileSize && dto.fileSize>=0?BigInt(Math.floor(dto.fileSize)):null,sourceApp:(dto.sourceApp||'Unknown').slice(0,100),reason:(dto.reason||'Cài đặt hoặc mở file cần IT phê duyệt').slice(0,500)}});
  await prisma.auditLog.create({data:{actor:device.hostname,action:'FILE_ACCESS_REQUEST',targetType:'FILE_ACCESS_REQUEST',targetId:row.id,details:{fileName:row.fileName,sha256:row.sha256}}});
  return serializeFileRequest(row);
 }
 @Post('check') async check(@Headers('x-agent-key') key:string,@Body() dto:{deviceCode:string;sha256?:string}){
  checkAgentKey(key);
  if(!dto?.sha256) return {allowed:false};
  const device=await prisma.device.findUnique({where:{deviceCode:dto.deviceCode}});
  if(!device) throw new NotFoundException('Device not registered');
  const approved=await prisma.fileAccessRequest.findFirst({where:{deviceId:device.id,sha256:dto.sha256,status:RequestStatus.APPROVED}});
  return {allowed:!!approved};
 }
}

@Controller('agent/file-requests') class AgentFileRequestQueryController {
 @Post('query') async query(@Headers('x-agent-key') key:string,@Body() dto:{deviceCode:string}){
  checkAgentKey(key);
  const device=await prisma.device.findUnique({where:{deviceCode:dto.deviceCode}});
  if(!device) throw new NotFoundException('Device not registered');
  const rows=await prisma.fileAccessRequest.findMany({where:{deviceId:device.id},orderBy:{requestedAt:'desc'},take:2000});
  return rows.map(serializeFileRequest);
 }
 @Post(':id/unlock') async unlock(@Headers('x-agent-key') key:string,@Param('id') id:string,@Body() dto:FileUnlockDto){
  checkAgentKey(key);
  const current=await prisma.fileAccessRequest.findUnique({where:{id},include:{device:true}});
  if(!current) throw new NotFoundException('File request not found');
  const passwordAlive=!!current.device.unlockPasswordHash && (!current.device.unlockPasswordExpiresAt || current.device.unlockPasswordExpiresAt.getTime()>Date.now());
  const devicePasswordOk=passwordAlive && await bcrypt.compare(dto.password,current.device.unlockPasswordHash!);
  let actorName=current.device.hostname;
  if(devicePasswordOk){
   // One-time password: it releases the files picked in the popup (every held file when an older popup sends no list), then stops working.
   // Clearing only if the hash is unchanged makes two simultaneous attempts unable to use it twice.
   const now=new Date();
   const consumed=await prisma.device.updateMany({where:{id:current.deviceId,unlockPasswordHash:current.device.unlockPasswordHash},data:{unlockPasswordHash:null,unlockPasswordUsedAt:now}});
   if(consumed.count!==1) throw new UnauthorizedException('Device password already used');
   const picked=dto.requestIds?.length?{id:{in:[id,...dto.requestIds]}}:{};
   const released=await prisma.fileAccessRequest.updateMany({where:{deviceId:current.deviceId,status:RequestStatus.PENDING,...picked},data:{status:RequestStatus.APPROVED,unlockMethod:'DEVICE_PASSWORD',decidedBy:actorName,decidedAt:now,decisionNote:'Unlocked with one-time device password'}});
   await prisma.auditLog.create({data:{actor:actorName,action:'UNLOCK_FILE_WITH_DEVICE_PASSWORD',targetType:'DEVICE',targetId:current.deviceId,details:{fileName:current.fileName,released:released.count}}});
   return serializeFileRequest(await prisma.fileAccessRequest.findUnique({where:{id}}));
  }
  const user=dto.username?await prisma.user.findUnique({where:{username:dto.username}}):null;
  if(!user || (user.role!==UserRole.ADMIN && user.role!==UserRole.IT) || !(await bcrypt.compare(dto.password,user.passwordHash))) throw new UnauthorizedException('Device password rejected');
  actorName=user.username;
  const row=await prisma.fileAccessRequest.update({where:{id},data:{status:RequestStatus.APPROVED,unlockMethod:'IT_CREDENTIAL',decidedBy:actorName,decidedAt:new Date(),decisionNote:'Unlocked with IT credentials'}});
  await prisma.auditLog.create({data:{actor:actorName,action:'UNLOCK_FILE_WITH_IT_CREDENTIAL',targetType:'FILE_ACCESS_REQUEST',targetId:id,details:{fileName:row.fileName}}});
  return serializeFileRequest(row);
 }
}

@Module({imports:[JwtModule.register({secret:process.env.JWT_SECRET||'unsafe-dev-secret',signOptions:{expiresIn:'8h'}})],controllers:[HealthController,AuthController,AgentController,AgentDownloadsController,AgentFileRequestsController,AgentFileRequestQueryController,DownloadsController,ApplicationControlController,DevicesController,NetworkController,AuditController,AllowedExtensionsController],providers:[PrismaService,JwtAuthGuard]}) export class AppModule {}
