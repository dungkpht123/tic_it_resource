<script setup lang="ts">
import {ref,onMounted,onUnmounted,computed,nextTick} from 'vue'; import api from './api';
import LanAddresses from './LanAddresses.vue';
import {Monitor,ShieldCheck,Download,Wifi,Activity,FileText,LogOut,RefreshCw,X,FileCheck,Plus,Trash2,Menu,Laptop,Server,Ban,ArrowDown,ArrowUp,Gauge,Clock,KeyRound} from 'lucide-vue-next';
import TrafficChart, {type TrafficRow} from './TrafficChart.vue'; import AppTrafficList, {type AppTrafficRow} from './AppTrafficList.vue'; import NetworkControls from './NetworkControls.vue';
import {t,lang,setLang,LANGS,localeTag,elLocale} from './i18n';
const token=ref(localStorage.getItem('itrm_token')||''); const username=ref('admin'); const password=ref(''); const loginError=ref(''); const devices=ref<any[]>([]); const downloads=ref<any[]>([]); const audit=ref<any[]>([]); const networkRows=ref<any[]>([]); const networkSamples=ref<any[]>([]); const selectedNetwork=ref<any>(null); const networkDetail=ref<any>(null); const active=ref('overview'); const loading=ref(false); const notice=ref(''); const pwdDialog=ref(false); const pwdDevice=ref<any>(null); const devicePassword=ref(''); const pwdBusy=ref(false); let networkTimer:number|undefined;
const onlineCount=computed(()=>devices.value.filter(d=>d.status==='ONLINE').length); const activePasswords=computed(()=>devices.value.filter(d=>d.hasUnlockPassword).length); const todayTraffic=computed(()=>networkRows.value.reduce((sum,row)=>sum+(row.todayRxBytes||0)+(row.todayTxBytes||0),0)); const allowedExtensions=ref<any[]>([]); const networkApps=ref<any[]>([]); const newExtension=ref(''); const extBusy=ref(false);

// ---- Layout state: navigation, mobile drawer, phone breakpoint (cards instead of tables) ----
// Labels are i18n keys (Vietnamese source text); the template passes them through t().
const NAV=[
 {key:'overview',label:'Tổng quan',icon:Activity,group:'Giám sát',desc:'Tình trạng chung của thiết bị, mạng và file tải xuống'},
 {key:'devices',label:'Thiết bị',icon:Monitor,group:'Giám sát',desc:'Tên máy, địa chỉ IP và dải mạng LAN do Agent tự nhận'},
 {key:'network',label:'Mạng',icon:Wifi,group:'Giám sát',desc:'Tốc độ, lưu lượng và ứng dụng dùng mạng của từng máy'},
 {key:'extensions',label:'Gỡ chặn đuôi file',icon:FileCheck,group:'Kiểm soát',desc:'Đuôi file được tải về bình thường, không cần mật khẩu'},
 {key:'downloads',label:'Lịch sử tải xuống',icon:Download,group:'Lịch sử',desc:'Các lần tải xuống Agent đã giữ lại trên máy nhân viên'},
 {key:'audit',label:'Nhật ký quản trị',icon:FileText,group:'Lịch sử',desc:'Thao tác gần đây của quản trị viên'},
];
const GROUPS=['Giám sát','Kiểm soát','Lịch sử'];
const page=computed(()=>NAV.find(n=>n.key===active.value)||NAV[0]);
const menuOpen=ref(false);
const phoneQuery=window.matchMedia('(max-width: 900px)'); const isMobile=ref(phoneQuery.matches); const onPhoneQuery=(e:MediaQueryListEvent)=>{isMobile.value=e.matches;};
const liveRefresh=computed(()=>['network','overview','devices'].includes(active.value));
const devicesReady=ref(false);
const deviceError=ref('');
let deviceRequest=0;
async function refreshDevices(){
  if(!token.value)return;
  const request=++deviceRequest;
  try{
    // Finish before the next 10 s poll, even when the LAN connection stalls.
    const {data}=await api.get('/devices',{timeout:9000});
    if(request!==deviceRequest)return;
    if(!Array.isArray(data))throw new Error('Invalid device list');
    devices.value=data;
    devicesReady.value=true;
    deviceError.value='';
  }catch(e:any){
    if(request!==deviceRequest)return;
    const status=e.response?.status;
    deviceError.value=t('Không cập nhật được danh sách thiết bị')+(status?` (HTTP ${status})`:'');
  }
}
function go(key:string){active.value=key; menuOpen.value=false; window.scrollTo({top:0}); if(key==='network') loadAll(); else if(key==='devices') refreshDevices();}

async function login(){try{const r=await api.post('/auth/login',{username:username.value,password:password.value}); token.value=r.data.accessToken; localStorage.setItem('itrm_token',token.value); loginError.value=''; await loadAll();}catch(e:any){loginError.value=e?.response?.data?.message||t('Không đăng nhập được');}}
function logout(){
  if(localStorage.getItem('itrm_token')===token.value)localStorage.removeItem('itrm_token');
  token.value=''; password.value=''; loginError.value=''; notice.value=''; loading.value=false;
  ++deviceRequest;
  devices.value=[]; devicesReady.value=false; deviceError.value='';
  downloads.value=[]; audit.value=[]; allowedExtensions.value=[]; networkRows.value=[];
  networkApps.value=[]; controls.value=null; closeNetwork();
  closePassword(); pwdDevice.value=null; active.value='overview'; menuOpen.value=false;
}
// This backend's JwtAuthGuard returns Nest's default 403 for invalid tokens.
// Other 403s can be permission errors. Never sign out a newer session for a late response.
const sessionInterceptor=api.interceptors.response.use(undefined,error=>{
  const {config,response}=error;
  const rejectedSession=response?.status===401 ||
    (response?.status===403 && config?.url==='/devices' && response.data?.message==='Forbidden resource');
  if(rejectedSession && config?.url!=='/auth/login' && token.value &&
     config?.headers?.Authorization==='Bearer '+token.value){
    logout();
    loginError.value=t('Phiên đăng nhập không còn hợp lệ. Vui lòng đăng nhập lại.');
  }
  return Promise.reject(error);
});
async function loadExtensions(){try{allowedExtensions.value=(await api.get('/allowed-extensions')).data;}catch{}}
async function addExtension(){if(!newExtension.value.trim())return; extBusy.value=true; try{const r=await api.post('/allowed-extensions',{extension:newExtension.value}); notice.value=t('Đã gỡ chặn đuôi {ext}. Agent áp dụng trong khoảng 30 giây.',{ext:r.data.extension}); newExtension.value=''; await loadExtensions();}catch(e:any){notice.value=e?.response?.data?.message||t('Không thêm được đuôi file');}finally{extBusy.value=false;}}
async function removeExtension(row:any){if(!window.confirm(t('Chặn lại đuôi {ext}? File có đuôi này sẽ cần mật khẩu khi tải về.',{ext:row.extension})))return; try{await api.delete(`/allowed-extensions/${row.id}`); notice.value=t('Đã chặn lại đuôi {ext}',{ext:row.extension}); await loadExtensions();}catch(e:any){notice.value=e?.response?.data?.message||t('Không xóa được đuôi file');}}
async function loadAll(){
  const session=token.value;
  if(!session)return;
  loading.value=true;
  try{
    const [,l,dl,nw,ex,ap,nc]=await Promise.all([
      refreshDevices(),api.get('/audit'),api.get('/downloads').catch(()=>({data:[]})),
      api.get('/network').catch(()=>({data:[]})),api.get('/allowed-extensions').catch(()=>({data:[]})),
      api.get('/network/apps').catch(()=>({data:[]})),api.get('/network/controls').catch(()=>({data:null}))
    ]);
    if(token.value!==session)return;
    controls.value=nc.data; audit.value=l.data; downloads.value=dl.data; networkRows.value=nw.data;
    allowedExtensions.value=ex.data; networkApps.value=ap.data;
    if(selectedNetwork.value){
      const current=networkRows.value.find((x:any)=>x.id===selectedNetwork.value.id);
      if(current)selectedNetwork.value=current;
      await openNetwork(selectedNetwork.value);
    }
  }catch(e:any){
    if(token.value===session)notice.value=e?.response?.data?.message||t('Không tải được dữ liệu');
  }finally{if(token.value===session)loading.value=false;}
}
async function loadNetworkSamples(id:string){try{const r=await api.get(`/network/${id}/samples`); networkSamples.value=r.data;}catch{networkSamples.value=[];}}
async function openNetwork(row:any){selectedNetwork.value=row; try{const [detail]=await Promise.all([api.get(`/network/${row.id}/detail`), loadNetworkSamples(row.id)]); networkDetail.value=detail.data;}catch{networkDetail.value=null;}}
// User picked a machine: open its detail and bring it into view (auto-refresh calls openNetwork without scrolling).
async function showNetwork(row:any){await openNetwork(row); await nextTick(); document.getElementById('net-detail')?.scrollIntoView({behavior:'smooth',block:'start'});}
function closeNetwork(){selectedNetwork.value=null; networkDetail.value=null; networkSamples.value=[];}
const controls=ref<any>(null);
const liveAlerts=computed(()=>controls.value?.alerts?.filter((a:any)=>a.active).length??0);
const selectedId=computed(()=>selectedNetwork.value?.id);
const blockedCount=computed(()=>networkRows.value.filter(r=>r.networkBlocked && r.blockState==="applied" && !r.isManagementServer).length);
const netTodayRx=computed(()=>networkRows.value.reduce((s,r)=>s+(r.todayRxBytes||0),0));
const netTodayTx=computed(()=>networkRows.value.reduce((s,r)=>s+(r.todayTxBytes||0),0));
function dayLabel(date:string){return new Date(`${date}T12:00:00Z`).toLocaleDateString(localeTag.value,{day:'2-digit',month:'2-digit',timeZone:'UTC'});}
const pad2=(n:number)=>String(n).padStart(2,'0');
// Hours of today up to the current hour only: future hours are not "0 traffic", they have not happened yet.
const hourRows=computed<TrafficRow[]>(()=>{const d=networkDetail.value; if(!d?.hours) return []; const now=typeof d.currentHour==='number'?d.currentHour:23; return d.hours.filter((h:any)=>h.hour<=now).map((h:any)=>({key:`h${h.hour}`,label:t('{h}h',{h:h.hour}),full:t(h.hour===now?'{from} – {to} hôm nay (đang diễn ra)':'{from} – {to} hôm nay',{from:`${pad2(h.hour)}:00`,to:`${pad2(h.hour+1)}:00`}),rx:h.rxBytes||0,tx:h.txBytes||0}));});
const dayRows=computed<TrafficRow[]>(()=>{const d=networkDetail.value; if(!d?.days) return []; const last=d.days.length-1; return d.days.map((x:any,i:number)=>{const date=new Date(`${x.date}T12:00:00Z`).toLocaleDateString(localeTag.value,{weekday:'long',day:'2-digit',month:'2-digit',year:'numeric',timeZone:'UTC'}); return {key:x.date,label:i===last?t('Hôm nay'):dayLabel(x.date),full:i===last?t('{date} (hôm nay)',{date}):date,rx:x.rxBytes||0,tx:x.txBytes||0};});});
const companyAppRows=computed<AppTrafficRow[]>(()=>networkApps.value.map((x:any)=>({name:x.name,rx:x.rxBytes,tx:x.txBytes,note:t('{n} máy · nhiều nhất: {top}',{n:x.devices,top:x.topDevice})})));
const currentAppRows=computed<AppTrafficRow[]>(()=>selectedNetwork.value?.status==='ONLINE'?(networkDetail.value?.currentApps||[]).map((x:any)=>({name:x.name,rx:x.rxPerSec,tx:x.txPerSec})):[]);
const todayAppRows=computed<AppTrafficRow[]>(()=>(networkDetail.value?.appsToday||[]).map((x:any)=>({name:x.name,rx:x.rxBytes,tx:x.txBytes})));
const todayTotals=computed(()=>hourRows.value.reduce((s,r)=>({rx:s.rx+r.rx,tx:s.tx+r.tx}),{rx:0,tx:0}));
const peakHour=computed(()=>{let best:TrafficRow|null=null; for(const r of hourRows.value){if(r.rx+r.tx>0 && (!best || r.rx+r.tx>best.rx+best.tx)) best=r;} return best?{...best,label:`${pad2(Number(best.key.slice(1)))}:00 – ${pad2(Number(best.key.slice(1))+1)}:00`}:null;});
// Average speed of one sample = its bytes / seconds since the previous sample (rows are newest first).
function sampleSeconds(i:number){const rows=networkSamples.value; const next=rows[i+1]; if(!next) return 15; return Math.max(1,(new Date(rows[i].receivedAt).getTime()-new Date(next.receivedAt).getTime())/1000);}
function sampleRate(i:number,bytes:number){return formatRate(Math.round((bytes||0)/sampleSeconds(i)));}
function formatBytes(n:number){if(!n) return '0 B'; const units=['B','KB','MB','GB','TB']; let value=n; let i=0; while(value>=1024 && i<units.length-1){value/=1024;i++;} return `${value.toFixed(i?1:0)} ${units[i]}`;}
function formatRate(n:number){return `${formatBytes(n)}/s`;}
async function issuePassword(row:any){pwdDevice.value=row; devicePassword.value=''; pwdBusy.value=true; try{const r=await api.patch(`/devices/${row.id}/unlock-password`); devicePassword.value=r.data.password; pwdDialog.value=true; notice.value=t('Đã cấp mật khẩu ngẫu nhiên cho máy {host}. Mật khẩu chỉ dùng 1 lần, hết hạn sau 5 giờ.',{host:row.hostname}); await loadAll();}catch(e:any){notice.value=e?.response?.data?.message||t('Không cấp được mật khẩu');}finally{pwdBusy.value=false;}}
async function copyPassword(){if(!devicePassword.value)return; try{await navigator.clipboard.writeText(devicePassword.value); notice.value=t('Đã sao chép mật khẩu máy');}catch{notice.value=t('Hãy copy mật khẩu trên màn hình');}}
function closePassword(){pwdDialog.value=false; devicePassword.value='';}
// The device password is one-time: once it unlocks files the next download needs a new one.
function passwordLabel(row:any){if(row.hasUnlockPassword)return t('Chưa dùng'); if(row.passwordUsed)return t('Đã dùng'); if(row.passwordExpired)return t('Hết hạn'); return t('Chưa cấp');}
function passwordNote(row:any){if(row.hasUnlockPassword)return t('Hết hạn {t}',{t:fmtShort(row.unlockPasswordExpiresAt)}); if(row.passwordUsed)return t('Dùng lúc {t}',{t:fmtShort(row.unlockPasswordUsedAt)}); if(row.passwordExpired)return t('Hết hạn lúc {t}',{t:fmtShort(row.unlockPasswordExpiresAt)}); return '';}
function passwordTone(row:any){if(row.hasUnlockPassword)return 'ok'; if(row.passwordUsed)return 'mute'; if(row.passwordExpired)return 'bad'; return 'warn';}

// ---- Display helpers ----
function fmtTime(d:any){return d?new Date(d).toLocaleString(localeTag.value):'—';}
function fmtShort(d:any){return d?new Date(d).toLocaleString(localeTag.value,{hour:'2-digit',minute:'2-digit',day:'2-digit',month:'2-digit'}):'—';}
const HELD:Record<string,[string,string]>={PENDING:['Đang giữ','warn'],APPROVED:['Đã mở khóa','ok'],REJECTED:['Từ chối','bad'],EXPIRED:['Hết hạn','mute']};
function heldState(row:any):[string,string]{const [label,tone]=HELD[row.status]||[row.status,'mute']; return [t(label),tone];}
// Files released before the one-time password existed were approved by IT in the console (no unlockMethod).
function releasedBy(row:any){return t(row.unlockMethod==='DEVICE_PASSWORD'?'Mật khẩu máy':row.unlockMethod==='IT_CREDENTIAL'?'Tài khoản IT':'IT duyệt');}
function fileExt(name:string){const i=name?.lastIndexOf('.')??-1; return i>0?name.slice(i).toLowerCase():'—';}
function ago(d:any){if(!d) return t('chưa có'); const s=Math.max(0,(Date.now()-new Date(d).getTime())/1000); if(s<60) return t('vừa xong'); if(s<3600) return t('{n} phút trước',{n:Math.floor(s/60)}); if(s<86400) return t('{n} giờ trước',{n:Math.floor(s/3600)}); return t('{n} ngày trước',{n:Math.floor(s/86400)});}
const online=(row:any)=>row?.status==='ONLINE';

onMounted(()=>{phoneQuery.addEventListener('change',onPhoneQuery); if(token.value)loadAll(); networkTimer=window.setInterval(()=>{if(token.value && liveRefresh.value && !loading.value) { if(active.value==='devices') refreshDevices(); else loadAll(); }},10000);});
onUnmounted(()=>{api.interceptors.response.eject(sessionInterceptor); phoneQuery.removeEventListener('change',onPhoneQuery); if(networkTimer) window.clearInterval(networkTimer);});
</script>

<template>
<el-config-provider :locale="elLocale">
<!-- ===================== Login ===================== -->
<div v-if="!token" class="login">
  <section class="login-art">
    <div class="brand"><div class="brand-mark"><ShieldCheck/></div><div><b>TIC IT CONTROL</b><small>RESOURCE MANAGEMENT</small></div></div>
    <div>
      <h1>{{t('Trung tâm điều khiển tài nguyên IT')}}</h1>
      <p>{{t('Theo dõi thiết bị, lưu lượng mạng và kiểm soát file tải xuống của toàn công ty tại một nơi.')}}</p>
      <ul class="login-points">
        <li><i></i>{{t('Tên máy, địa chỉ IP và dải mạng LAN')}}</li>
        <li><i></i>{{t('Lưu lượng mạng và ứng dụng dùng mạng nhiều')}}</li>
        <li><i></i>{{t('Giữ file tải xuống, mở bằng mật khẩu do IT cấp')}}</li>
      </ul>
    </div>
    <small class="muted">Internal IT Operations · MVP 1.2</small>
  </section>
  <section class="login-form">
    <div class="login-card">
      <div class="lang-switch" role="group" :aria-label="t('Ngôn ngữ')"><button v-for="l in LANGS" :key="l.code" type="button" :class="{on:lang===l.code}" :aria-pressed="lang===l.code" @click="setLang(l.code)">{{l.label}}</button></div>
      <div class="brand"><div class="brand-mark"><ShieldCheck/></div><div><b>TIC IT CONTROL</b><small>RESOURCE MANAGEMENT</small></div></div>
      <h2>{{t('Đăng nhập')}}</h2>
      <p>{{t('Cổng quản trị dành cho bộ phận IT')}}</p>
      <el-form @submit.prevent="login">
        <el-form-item><el-input v-model="username" :placeholder="t('Tên đăng nhập')" size="large"/></el-form-item>
        <el-form-item><el-input v-model="password" :placeholder="t('Mật khẩu')" type="password" show-password size="large" @keyup.enter="login"/></el-form-item>
        <el-alert v-if="loginError" :title="loginError" type="error" :closable="false" style="margin-bottom:14px"/>
        <el-button type="primary" size="large" class="full" :loading="loading" @click="login">{{t('Đăng nhập')}}</el-button>
      </el-form>
      <small>{{t('Dùng tài khoản ADMIN đã cấu hình trong file .env của máy chủ.')}}</small>
    </div>
  </section>
</div>

<!-- ===================== Console ===================== -->
<div v-else class="shell" :class="{'menu-open':menuOpen}">
  <div class="scrim" @click="menuOpen=false"></div>
  <aside class="sidebar">
    <div class="brand"><div class="brand-mark"><ShieldCheck/></div><div><b>TIC IT CONTROL</b><small>RESOURCE MANAGEMENT</small></div></div>
    <nav>
      <div v-for="g in GROUPS" :key="g" class="nav-group">
        <div class="nav-label">{{t(g)}}</div>
        <button v-for="n in NAV.filter(x=>x.group===g)" :key="n.key" class="nav-item" :class="{active:active===n.key}" @click="go(n.key)">
          <component :is="n.icon"/>{{t(n.label)}}<span v-if="n.key==='network' && liveAlerts" class="nav-badge">{{liveAlerts}}</span>
        </button>
      </div>
    </nav>
    <div class="lang-switch" role="group" :aria-label="t('Ngôn ngữ')"><button v-for="l in LANGS" :key="l.code" type="button" :class="{on:lang===l.code}" :aria-pressed="lang===l.code" @click="setLang(l.code)">{{l.label}}</button></div>
    <div class="side-foot">
      <div class="avatar">IT</div>
      <div><b>{{username||'admin'}}</b><small>{{t('Quản trị viên IT')}}</small></div>
      <button class="icon-btn" :title="t('Đăng xuất')" :aria-label="t('Đăng xuất')" @click="logout"><LogOut/></button>
    </div>
  </aside>

  <main class="content">
    <div class="mobile-bar">
      <button class="icon-btn menu-btn" :aria-label="t('Mở menu')" @click="menuOpen=true"><Menu/></button>
      <div class="brand"><div class="brand-mark"><ShieldCheck/></div><b>TIC IT CONTROL</b></div>
      <span class="spacer"></span>
      <button class="icon-btn" :aria-label="t('Làm mới')" @click="loadAll"><RefreshCw/></button>
    </div>

    <header class="page-head">
      <div><span class="eyebrow">{{t(page.group)}}</span><h1>{{t(page.label)}}</h1><p>{{t(page.desc)}}</p></div>
      <div class="head-actions">
        <span v-if="liveRefresh" class="live"><i></i>{{t('Tự cập nhật mỗi 10 giây')}}</span>
        <el-button :icon="RefreshCw" :loading="loading" @click="loadAll">{{t('Làm mới')}}</el-button>
      </div>
    </header>
    <el-alert v-if="notice" :title="notice" type="info" show-icon closable @close="notice=''" class="notice"/>
    <el-alert v-if="deviceError && (active==='devices'||active==='overview')" :title="deviceError" type="warning" show-icon :closable="false" class="notice"/>

    <Transition name="page" mode="out-in">
    <!-- ===================== Overview ===================== -->
    <section v-if="!devicesReady && (active==='devices'||active==='overview')" key="devices-unavailable" class="panel">
      <div class="empty" role="status">{{deviceError?t('Kiểm tra kết nối đến máy chủ IT rồi nhấn Làm mới.'):t('Đang tải danh sách thiết bị…')}}</div>
    </section>
    <section v-else-if="active==='overview'" key="overview">
      <el-alert v-if="liveAlerts" type="warning" show-icon :closable="false" class="notice"><template #title>{{t('{n} cảnh báo lưu lượng đang vượt ngưỡng',{n:liveAlerts})}} <el-button text type="primary" @click="go('network')">{{t('Xem mạng')}}</el-button></template></el-alert>
      <div class="stats">
        <div class="stat"><div class="stat-top"><span class="stat-ico"><Monitor/></span>{{t('Tổng thiết bị')}}</div><strong>{{devices.length}}</strong><small>{{t('Máy đã cài Agent')}}</small></div>
        <div class="stat ok"><div class="stat-top"><span class="stat-ico"><Activity/></span>{{t('Đang trực tuyến')}}</div><strong>{{onlineCount}}</strong><small>{{t('{n} máy ngoại tuyến',{n:devices.length-onlineCount})}}</small></div>
        <div class="stat"><div class="stat-top"><span class="stat-ico"><KeyRound/></span>{{t('Mật khẩu chưa dùng')}}</div><strong>{{activePasswords}}</strong><small>{{t('Mỗi mật khẩu mở file được 1 lần')}}</small></div>
        <div class="stat"><div class="stat-top"><span class="stat-ico"><Gauge/></span>{{t('Lưu lượng hôm nay')}}</div><strong>{{formatBytes(todayTraffic)}}</strong><small>{{t('Tải xuống + tải lên, mọi máy')}}</small></div>
      </div>
      <div class="grid-2 section-gap">
        <div class="panel">
          <div class="panel-head"><div><h3>{{t('Thiết bị')}}</h3><p>{{t('Sắp theo lần kết nối gần nhất')}}</p></div><el-button text type="primary" @click="go('devices')">{{t('Xem tất cả')}}</el-button></div>
          <div v-if="!devices.length" class="empty">{{t('Chưa có Agent nào đăng ký')}}</div>
          <div v-else class="rows">
            <div v-for="d in devices.slice(0,6)" :key="d.id" class="row-item">
              <span class="dot-ico"><Laptop/></span>
              <div class="grow"><div class="cell-main">{{d.hostname}}</div><span v-if="d.employeeLabel" class="cell-sub">{{d.employeeLabel}}</span><LanAddresses :device="d"/></div>
              <div class="side"><span class="pill" :class="online(d)?'ok':'mute'"><i></i>{{online(d)?t('Trực tuyến'):t('Ngoại tuyến')}}</span><span class="cell-sub">{{ago(d.lastSeenAt)}}</span></div>
            </div>
          </div>
        </div>
        <div class="panel">
          <div class="panel-head"><div><h3>{{t('Tải xuống gần đây')}}</h3><p>{{t('File Agent giữ lại. Nhân viên mở bằng mật khẩu IT cấp.')}}</p></div><el-button text type="primary" @click="go('downloads')">{{t('Xem tất cả')}}</el-button></div>
          <div v-if="!downloads.length" class="empty">{{t('Chưa có lần tải xuống nào bị giữ')}}</div>
          <div v-else class="rows">
            <div v-for="f in downloads.slice(0,6)" :key="f.id" class="row-item">
              <span class="dot-ico"><Download/></span>
              <div class="grow"><div class="cell-main" :title="f.fileName">{{f.fileName}}</div><span class="cell-sub">{{f.device?.hostname||'—'}} · {{ago(f.requestedAt)}}</span></div>
              <div class="side"><span class="pill" :class="heldState(f)[1]"><i></i>{{heldState(f)[0]}}</span></div>
            </div>
          </div>
        </div>
      </div>
    </section>

    <!-- ===================== Devices ===================== -->
    <section v-else-if="active==='devices'" key="devices">
      <div class="panel">
        <div class="panel-head"><div><h3>{{t('Danh sách thiết bị')}}</h3><p>{{t('{n} máy · {online} trực tuyến. Đặt tên nhân viên ở mục Mạng, trong Cài đặt của từng máy.',{n:devices.length,online:onlineCount})}}</p></div></div>
        <div v-if="isMobile" class="cards">
          <div v-if="!devices.length" class="empty">{{t('Chưa có thiết bị. Hãy cài Agent trên máy nhân viên.')}}</div>
          <article v-for="d in devices" :key="d.id" class="card">
            <div class="card-head">
              <div class="grow"><div class="cell-main">{{d.hostname}}</div><span v-if="d.employeeLabel" class="cell-sub">{{d.employeeLabel}}</span></div>
              <span class="pill" :class="online(d)?'ok':'mute'"><i></i>{{online(d)?t('Trực tuyến'):t('Ngoại tuyến')}}</span>
            </div>
            <dl class="card-meta">
              <dt>{{t('IP và dải LAN')}}</dt><dd><LanAddresses :device="d"/></dd>
              <dt>{{t('Mật khẩu')}}</dt><dd><span class="pill" :class="passwordTone(d)"><i></i>{{passwordLabel(d)}}</span><span v-if="passwordNote(d)" class="cell-sub">{{passwordNote(d)}}</span></dd>
              <dt>{{t('Lần cuối')}}</dt><dd>{{ago(d.lastSeenAt)}}</dd>
            </dl>
            <div class="card-actions"><el-button type="primary" :loading="pwdBusy" @click="issuePassword(d)">{{d.hasUnlockPassword?t('Cấp lại mật khẩu'):t('Cấp mật khẩu mới')}}</el-button></div>
          </article>
        </div>
        <el-table v-else :data="devices" :empty-text="t('Chưa có thiết bị. Hãy cài Agent trên máy nhân viên.')">
          <el-table-column :label="t('Tên máy')" min-width="165" fixed>
            <template #default="s"><div class="cell-main" :title="s.row.hostname">{{s.row.hostname}}</div><span class="cell-sub" v-if="s.row.employeeLabel">{{s.row.employeeLabel}}</span></template>
          </el-table-column>
          <el-table-column :label="t('Địa chỉ IP và dải mạng LAN')" min-width="280">
            <template #default="s"><LanAddresses :device="s.row"/></template>
          </el-table-column>
          <el-table-column :label="t('Trạng thái')" width="135">
            <template #default="s"><div class="stack"><span class="pill" :class="online(s.row)?'ok':'mute'"><i></i>{{online(s.row)?t('Trực tuyến'):t('Ngoại tuyến')}}</span><span class="cell-sub" :title="fmtTime(s.row.lastSeenAt)">{{ago(s.row.lastSeenAt)}}</span></div></template>
          </el-table-column>
          <el-table-column :label="t('Mật khẩu máy')" width="175">
            <template #default="s"><div class="stack"><span class="pill" :class="passwordTone(s.row)"><i></i>{{passwordLabel(s.row)}}</span><span v-if="passwordNote(s.row)" class="cell-sub">{{passwordNote(s.row)}}</span></div></template>
          </el-table-column>
          <el-table-column width="150" fixed="right" align="right">
            <template #default="s"><el-button type="primary" size="small" :loading="pwdBusy" @click="issuePassword(s.row)">{{s.row.hasUnlockPassword?t('Cấp lại'):t('Cấp mật khẩu')}}</el-button></template>
          </el-table-column>
        </el-table>
      </div>
      <el-dialog v-model="pwdDialog" :title="t('Mật khẩu mở khóa')" :width="isMobile?'92%':'420px'" @closed="closePassword">
        <p v-if="pwdDevice">{{t('Máy')}}: <b>{{pwdDevice.hostname}}</b></p>
        <p>{{t('Đưa mật khẩu này cho nhân viên.')}} <b>{{t('Mật khẩu chỉ dùng được 1 lần trong 5 giờ.')}}</b> {{t('Nhập một lần sẽ mở mọi file đang bị giữ trên máy. Lần tải sau phải cấp mật khẩu mới.')}}</p>
        <div class="generated-password">{{devicePassword}}</div>
        <template #footer><el-button @click="copyPassword">{{t('Sao chép')}}</el-button><el-button type="primary" @click="closePassword">{{t('Xong')}}</el-button></template>
      </el-dialog>
    </section>

    <!-- ===================== Network ===================== -->
    <section v-else-if="active==='network'" key="network">
      <div class="stats">
        <div class="stat"><div class="stat-top"><span class="stat-ico"><Server/></span>{{t('Máy đang theo dõi')}}</div><strong>{{networkRows.length}}</strong><small>{{t('{n} máy đang gửi số liệu',{n:networkRows.filter(online).length})}}</small></div>
        <div class="stat bad"><div class="stat-top"><span class="stat-ico"><Ban/></span>{{t('Đang chặn mạng')}}</div><strong>{{blockedCount}}</strong><small>{{t('Agent đã xác nhận')}}</small></div>
        <div class="stat"><div class="stat-top"><span class="stat-ico"><ArrowDown/></span>{{t('Tải xuống hôm nay')}}</div><strong>{{formatBytes(netTodayRx)}}</strong><small>{{t('Tổng nhận trên các máy')}}</small></div>
        <div class="stat"><div class="stat-top"><span class="stat-ico"><ArrowUp/></span>{{t('Tải lên hôm nay')}}</div><strong>{{formatBytes(netTodayTx)}}</strong><small>{{t('Tổng gửi trên các máy')}}</small></div>
      </div>

      <NetworkControls :rows="networkRows" :controls="controls" :selected-id="selectedId"
        @select="showNetwork" @refresh="loadAll" @notice="notice=$event"/>

      <div v-if="selectedNetwork && networkDetail" id="net-detail" class="panel detail-anchor">
        <div class="panel-head">
          <div><h3>{{t('Chi tiết: {name}',{name:selectedNetwork.hostname})}} {{selectedNetwork.employeeLabel?'· '+selectedNetwork.employeeLabel:''}}</h3><LanAddresses :device="selectedNetwork"/><p>{{t('Rê chuột hoặc chạm vào cột để xem số liệu. Bấm "Xem bảng" để xem dạng số.')}}</p></div>
          <div class="panel-actions"><span class="pill" :class="online(selectedNetwork)?'ok':'mute'"><i></i>{{online(selectedNetwork)?t('Trực tuyến'):t('Ngoại tuyến')}}</span><el-button size="small" :icon="X" @click="closeNetwork">{{t('Đóng')}}</el-button></div>
        </div>
        <div class="stats flat">
          <div class="stat"><div class="stat-top"><span class="stat-ico"><ArrowDown/></span>{{t('Tải xuống hôm nay')}}</div><strong>{{formatBytes(todayTotals.rx)}}</strong><small>{{t('Dữ liệu máy nhận về')}}</small></div>
          <div class="stat"><div class="stat-top"><span class="stat-ico"><ArrowUp/></span>{{t('Tải lên hôm nay')}}</div><strong>{{formatBytes(todayTotals.tx)}}</strong><small>{{t('Dữ liệu máy gửi đi')}}</small></div>
          <div class="stat"><div class="stat-top"><span class="stat-ico"><Clock/></span>{{t('Giờ dùng nhiều nhất')}}</div><strong>{{peakHour?peakHour.label:'—'}}</strong><small>{{peakHour?t('{size} trong giờ này',{size:formatBytes(peakHour.rx+peakHour.tx)}):t('Chưa có dữ liệu hôm nay')}}</small></div>
          <div class="stat"><div class="stat-top"><span class="stat-ico"><Gauge/></span>{{t('Tốc độ hiện tại')}}</div><strong>{{online(selectedNetwork)?formatRate((selectedNetwork.rxBytesPerSec||0)+(selectedNetwork.txBytesPerSec||0)):'—'}}</strong><small>{{online(selectedNetwork)?'↓ '+formatRate(selectedNetwork.rxBytesPerSec||0)+' · ↑ '+formatRate(selectedNetwork.txBytesPerSec||0):t('Máy đang ngoại tuyến')}}</small></div>
        </div>
        <TrafficChart :title="t('Hôm nay theo giờ')" :subtitle="t('Mỗi cột là tổng dung lượng trong 1 giờ')" :rows="hourRows" :empty-text="t('Hôm nay máy chưa gửi dữ liệu lưu lượng')"/>
        <TrafficChart :title="t('14 ngày gần nhất')" :subtitle="t('Mỗi cột là tổng dung lượng trong 1 ngày')" :rows="dayRows" :empty-text="t('Chưa có dữ liệu trong 14 ngày gần nhất')"/>
        <div class="app-grid">
          <AppTrafficList :title="t('Ứng dụng đang dùng mạng')" :subtitle="t('Tốc độ trung bình trong 15 giây gần nhất')" :rows="currentAppRows" rate :empty-text="online(selectedNetwork)?t('Không có ứng dụng nào đang dùng mạng'):t('Máy đang ngoại tuyến')"/>
          <AppTrafficList :title="t('Ứng dụng dùng mạng hôm nay')" :subtitle="t('Tổng dung lượng từ 0h hôm nay')" :rows="todayAppRows" :empty-text="t('Chưa có dữ liệu theo ứng dụng (cần Agent 1.2.16)')"/>
        </div>
      </div>

      <div class="panel">
        <AppTrafficList :title="t('Ứng dụng dùng mạng nhiều nhất hôm nay')" :subtitle="t('Toàn công ty, cộng dồn trên các máy cài Agent 1.2.16 trở lên. Đo theo ứng dụng nên tổng có thể chênh nhẹ so với số của card mạng.')" :rows="companyAppRows" :empty-text="t('Chưa có dữ liệu theo ứng dụng. Cần cài Agent 1.2.16 trên máy nhân viên.')"/>
      </div>

      <div v-if="selectedNetwork" class="panel">
        <div class="panel-head"><div><h3>{{t('Mẫu lưu lượng gần nhất: {name}',{name:selectedNetwork.hostname})}}</h3><p>{{t('Agent gửi 1 mẫu khoảng mỗi 15 giây. Mỗi dòng là dung lượng dùng từ mẫu trước, kèm tốc độ trung bình.')}}</p></div></div>
        <el-table :data="networkSamples" max-height="420" :empty-text="t('Chưa có mẫu lưu lượng')">
          <el-table-column :label="t('Thời điểm')" :min-width="isMobile?120:170"><template #default="s"><span class="num">{{new Date(s.row.receivedAt).toLocaleTimeString(localeTag)}}</span><span v-if="!isMobile" class="muted" style="margin-left:6px">{{new Date(s.row.receivedAt).toLocaleDateString(localeTag)}}</span></template></el-table-column>
          <el-table-column v-if="!isMobile" :label="t('Khoảng')" width="90"><template #default="s">{{t('{n} giây',{n:Math.round(sampleSeconds(s.$index))})}}</template></el-table-column>
          <el-table-column :label="t('Tải xuống')" min-width="150"><template #default="s"><span class="num">{{formatBytes(s.row.receivedBytes||0)}}</span> <small class="muted">· {{sampleRate(s.$index,s.row.receivedBytes)}}</small></template></el-table-column>
          <el-table-column :label="t('Tải lên')" min-width="150"><template #default="s"><span class="num">{{formatBytes(s.row.sentBytes||0)}}</span> <small class="muted">· {{sampleRate(s.$index,s.row.sentBytes)}}</small></template></el-table-column>
        </el-table>
      </div>
    </section>

    <!-- ===================== Allowed extensions ===================== -->
    <section v-else-if="active==='extensions'" key="extensions">
      <div class="panel">
        <div class="panel-head">
          <div><h3>{{t('Đuôi file được gỡ chặn ({n})',{n:allowedExtensions.length})}}</h3><p>{{t('File có đuôi trong danh sách được tải về bình thường. Bấm × để chặn lại. Agent áp dụng trong khoảng 30 giây.')}}</p></div>
          <div class="ext-add"><el-input v-model="newExtension" :placeholder="t('Ví dụ: .docx')" clearable @keyup.enter="addExtension"/><el-button type="primary" :icon="Plus" :loading="extBusy" @click="addExtension">{{t('Gỡ chặn')}}</el-button></div>
        </div>
        <div v-if="!allowedExtensions.length" class="empty">{{t('Chưa có đuôi nào được gỡ chặn, mọi file tải xuống đều cần mật khẩu')}}</div>
        <div v-else class="ext-grid">
          <div v-for="x in allowedExtensions" :key="x.id" class="ext-chip" :title="t('Thêm lúc {t}',{t:fmtTime(x.createdAt)})">
            <div><b>{{x.extension}}</b><br><small>{{x.createdBy==='system'?t('Mặc định'):x.createdBy||'—'}}</small></div>
            <button :aria-label="t('Chặn lại {ext}',{ext:x.extension})" @click="removeExtension(x)"><Trash2/></button>
          </div>
        </div>
      </div>
    </section>

    <!-- ===================== Downloads ===================== -->
    <section v-else-if="active==='downloads'" key="downloads">
      <div class="panel">
        <div class="panel-head"><div><h3>{{t('Lịch sử tải xuống')}}</h3><p>{{t('{n} file gần nhất Agent đã giữ lại. Nhân viên mở bằng mật khẩu máy IT cấp, mỗi mật khẩu dùng 1 lần.',{n:downloads.length})}}</p></div></div>
        <el-table :data="downloads" :empty-text="t('Chưa có file nào bị giữ')">
          <el-table-column :label="t('Thời gian')" width="140" fixed><template #default="s"><span :title="fmtTime(s.row.requestedAt)">{{ago(s.row.requestedAt)}}</span></template></el-table-column>
          <el-table-column :label="t('Máy tính')" min-width="150"><template #default="s"><span class="cell-main">{{s.row.device?.hostname||'—'}}</span></template></el-table-column>
          <el-table-column prop="fileName" :label="t('Tên file')" min-width="200" show-overflow-tooltip/>
          <el-table-column prop="sourceApp" :label="t('Nguồn')" width="110" show-overflow-tooltip/>
          <el-table-column :label="t('Loại')" width="90"><template #default="s"><span class="chip">{{fileExt(s.row.fileName)}}</span></template></el-table-column>
          <el-table-column :label="t('Dung lượng')" width="110" align="right"><template #default="s"><span class="num">{{s.row.fileSize?formatBytes(s.row.fileSize):'—'}}</span></template></el-table-column>
          <el-table-column :label="t('Trạng thái')" width="185"><template #default="s"><div class="stack"><span class="pill" :class="heldState(s.row)[1]"><i></i>{{heldState(s.row)[0]}}</span><span v-if="s.row.decidedAt" class="cell-sub" :title="fmtTime(s.row.decidedAt)">{{releasedBy(s.row)}} · {{fmtShort(s.row.decidedAt)}}</span></div></template></el-table-column>
        </el-table>
      </div>
    </section>

    <!-- ===================== Audit ===================== -->
    <section v-else key="audit">
      <div class="panel">
        <div class="panel-head"><div><h3>{{t('Nhật ký quản trị')}}</h3><p>{{t('{n} thao tác gần đây',{n:audit.length})}}</p></div></div>
        <el-table :data="audit" :empty-text="t('Chưa có nhật ký')">
          <el-table-column :label="t('Thời gian')" width="170" fixed><template #default="s"><span class="num">{{fmtTime(s.row.createdAt)}}</span></template></el-table-column>
          <el-table-column prop="actor" :label="t('Người thực hiện')" min-width="150" show-overflow-tooltip/>
          <el-table-column :label="t('Hành động')" min-width="230"><template #default="s"><span class="chip">{{s.row.action}}</span></template></el-table-column>
          <el-table-column prop="targetType" :label="t('Đối tượng')" min-width="150" show-overflow-tooltip/>
          <el-table-column label="ID" min-width="180" show-overflow-tooltip><template #default="s"><span class="mono">{{s.row.targetId||'—'}}</span></template></el-table-column>
        </el-table>
      </div>
    </section>
    </Transition>

    <div class="foot">TIC IT Resource Management · Internal IT Operations · MVP 1.2</div>
  </main>
</div>
</el-config-provider>
</template>
