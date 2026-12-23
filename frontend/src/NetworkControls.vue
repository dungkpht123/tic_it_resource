<script setup lang="ts">
import { computed, ref } from 'vue';
import { Bell, Settings2, Search, ArrowDown, ArrowUp, ChevronRight } from 'lucide-vue-next';
import api from './api';
import LanAddresses from './LanAddresses.vue';
import { appLabel } from './appNames';
import { t, localeTag } from './i18n';

type Settings = {uploadMbps:number;alertDownloadMbps:number;alertUploadMbps:number};
type Alert = {id:string;deviceId:string;device:{hostname:string;employeeLabel?:string};direction:string;thresholdMbps:number;measuredMbps:number;lastSeenAt:string;active:boolean};
const props=defineProps<{rows:any[];controls:{settings:Settings;alerts:Alert[]}|null;selectedId?:string}>();
const emit=defineEmits<{select:[row:any];refresh:[];notice:[text:string]}>();
const query=ref(''), mode=ref<'all'|'alert'|'override'|'error'>('all');
const settings=computed(()=>props.controls?.settings);
const alerts=computed(()=>props.controls?.alerts??[]);
const active=computed(()=>alerts.value.filter(a=>a.active));
const hasAlert=(id:string)=>active.value.some(a=>a.deviceId===id);
const isError=(row:any)=>row.blockState==='error'||row.qosState==='error';
const filtered=computed(()=>props.rows.filter(r=>{
  if(mode.value==='alert'&&!hasAlert(r.id)) return false;
  if(mode.value==='override'&&(r.isManagementServer||r.uploadOverrideMbps==null)) return false;
  if(mode.value==='error'&&!isError(r)) return false;
  const text=[r.hostname,r.employeeLabel,r.ipAddress,...(r.lanNetworks||[]).flatMap((a:any)=>[a.ip,a.subnet])].join(' ');
  return text.toLowerCase().includes(query.value.toLowerCase().trim());
}));
const cap=(n:number)=>n>0?n+' Mbps':t('Không giới hạn');
const threshold=(n:number)=>n>0?n+' Mbps':t('Tắt');
const freshSample=(r:any)=>r.status==='ONLINE' && r.lastSampleAt && Date.now()-new Date(r.lastSampleAt).getTime()<60000;
const rate=(v:number)=>((v||0)*8/1e6).toLocaleString(localeTag.value,{maximumFractionDigits:2});
function bytes(v:number) {
  const units=['B','KB','MB','GB','TB']; let i=0;
  while(v>=1024 && i<4){v/=1024;i++;}
  return v.toLocaleString(localeTag.value,{maximumFractionDigits:1})+' '+units[i];
}
const time=(v:string)=>v?new Date(v).toLocaleString(localeTag.value,{day:'2-digit',month:'2-digit',hour:'2-digit',minute:'2-digit'}):t('Chưa có');
// Vietnamese labels are i18n keys; translate where they are shown.
const states:Record<string,string>={offline:'Ngoại tuyến',unconfirmed:'Chưa xác nhận',stale:'Mất xác nhận',pending:'Đang chờ',error:'Lỗi',protected:'Máy chủ IT'};
const stateLabel=(k:string)=>t(states[k]||'Chưa xác nhận');
function connection(r:any){
  if(r.isManagementServer) return t('Máy chủ IT');
  if(r.blockState==='applied') return t(r.networkBlocked?'Đã chặn':'Đã mở');
  if(r.blockState==='pending') return t(r.networkBlocked?'Chờ chặn':'Chờ mở');
  return stateLabel(r.blockState);
}
function qos(r:any) {
  if(r.isManagementServer) return t('Miễn giới hạn');
  const source=t(r.uploadOverrideMbps==null?'Chung':'Riêng');
  return source+' · '+cap(r.uploadMbps);
}
const commonOpen=ref(false), editOpen=ref(false), alertsOpen=ref(false), busy=ref(false), error=ref('');
const common=ref<Settings>({uploadMbps:0,alertDownloadMbps:0,alertUploadMbps:0});
const employee=ref(''), editId=ref(''), custom=ref(0);
const selected=computed(()=>props.rows.find(d=>d.id===editId.value));
const choice=ref<'inherit'|'custom'|'free'>('inherit');
function editCommon(){
  if(!settings.value) return;
  const {uploadMbps,alertDownloadMbps,alertUploadMbps}=settings.value;
  common.value={uploadMbps,alertDownloadMbps,alertUploadMbps};
  error.value='';commonOpen.value=true;
}
function edit(r:any) {
  editId.value=r.id;employee.value=r.employeeLabel||'';
  choice.value=r.uploadOverrideMbps==null?'inherit':r.uploadOverrideMbps===0?'free':'custom';
  custom.value=r.uploadOverrideMbps || settings.value?.uploadMbps || 10;
  error.value='';editOpen.value=true;
}
function valid(n:number,min=0){return Number.isInteger(n)&&n>=min&&n<=10000;}
async function save(path:string,body:object,message:string) {
  if(busy.value) return;
  busy.value=true;error.value='';
  try{
    await api.patch(path,body);
    editOpen.value=false;commonOpen.value=false;
    emit('notice',message);emit('refresh');
  }catch(e:any){
    error.value=String(e.response?.data?.message||t('Không lưu được cấu hình'));
    if(!editOpen.value&&!commonOpen.value)emit('notice',error.value);
  }finally{busy.value=false;}
}
async function saveCommon(){
  if(!Object.values(common.value).every(n=>valid(n))){error.value=t('Nhập số nguyên từ 0 đến 10.000 Mbps.');return;}
  if(common.value.uploadMbps!==settings.value?.uploadMbps &&
    !window.confirm(t('Áp dụng mức tải lên {cap} cho các máy dùng mức chung, kể cả máy kết nối sau này?',{cap:cap(common.value.uploadMbps).toLowerCase()})))return;
  await save('/network/controls',common.value,t('Đã lưu cấu hình chung. Xem trạng thái xác nhận ở từng máy.'));
}
async function saveDevice(){
  const d=selected.value;if(!d)return;
  if(choice.value==='custom'&&!valid(custom.value,1)){error.value=t('Nhập mức từ 1 đến 10.000 Mbps.');return;}
  const uploadOverrideMbps=d.isManagementServer||choice.value==='inherit'?null:choice.value==='free'?0:custom.value;
  await save('/devices/'+d.id+'/network-settings',{employeeLabel:employee.value.trim(),uploadOverrideMbps},t('Đã lưu cài đặt cho {host}.',{host:d.hostname}));
}
async function toggle(r:any){
  const blocked=!r.networkBlocked;
  if(r.isManagementServer||(blocked&&!r.canBlock))return;
  if(blocked&&!window.confirm(t('Chặn kết nối ra ngoài của {host}? Thao tác ảnh hưởng cả mạng LAN. Agent giữ kết nối tới máy chủ IT.',{host:r.hostname})))return;
  await save('/devices/'+r.id+'/network',{blocked},t(blocked?'Đã gửi lệnh chặn mạng cho {host}.':'Đã gửi lệnh mở mạng cho {host}.',{host:r.hostname}));
}
function seeAlert(id:string){
  const r=props.rows.find(d=>d.id===id);
  if(r){alertsOpen.value=false;query.value='';mode.value='all';emit('select',r);}
}
</script>

<template>
  <section class="panel limits">
    <div class="policy-head">
      <div><h3>{{t('Băng thông và cảnh báo')}}</h3><p>{{t('Giới hạn tải lên bằng Windows QoS. Tốc độ đo bao gồm cả LAN.')}}</p></div>
      <div class="panel-actions">
        <el-button :icon="Bell" :type="active.length?'warning':'default'" plain @click="alertsOpen=true">{{t('Cảnh báo ({n})',{n:active.length})}}</el-button>
        <el-button :icon="Settings2" type="primary" :disabled="!settings" @click="editCommon">{{t('Cài đặt chung')}}</el-button>
      </div>
    </div>
    <div v-if="settings" class="totals">
      <div><span>{{t('Mức tải lên chung')}}</span><strong>{{cap(settings.uploadMbps)}}</strong></div>
      <div><span>{{t('Cảnh báo tải xuống')}}</span><strong>{{threshold(settings.alertDownloadMbps)}}</strong></div>
      <div><span>{{t('Cảnh báo tải lên')}}</span><strong>{{threshold(settings.alertUploadMbps)}}</strong></div>
    </div>
    <p v-else class="problem">{{t('Không tải được cài đặt mạng. Hãy làm mới trang.')}}</p>
    <button v-for="a in active.slice(0,3)" :key="a.id" class="warning-line" @click="seeAlert(a.deviceId)">
      <Bell :size="16"/> {{a.device.hostname}} {{a.device.employeeLabel?'· '+a.device.employeeLabel:''}}
      · {{t('{dir} {mbps} Mbps trong phút vừa qua, vượt ngưỡng {th} Mbps',{dir:t(a.direction==='upload'?'Tải lên':'Tải xuống'),mbps:a.measuredMbps.toLocaleString(localeTag),th:a.thresholdMbps})}} <ChevronRight :size="16"/>
    </button>
    <p v-if="rows.some(r=>!r.isManagementServer && r.blockState==='unconfirmed')" class="info">{{t('Máy chưa xác nhận cần Agent 1.2.18 trở lên để nhận giới hạn và lệnh chặn. Mở mạng trên bản cũ trước khi nâng cấp.')}}</p>
  </section>
  <section class="panel devices-net">
    <div class="policy-head">
      <div><h3>{{t('Lưu lượng theo máy')}}</h3><p>{{t('{shown} / {total} máy · Chọn tên máy để xem chi tiết.',{shown:filtered.length,total:rows.length})}}</p></div>
      <div class="filters">
        <el-input v-model="query" clearable :prefix-icon="Search" :placeholder="t('Tên máy, nhân viên, IP, dải LAN')" :aria-label="t('Tìm máy')"/>
        <el-select v-model="mode" :aria-label="t('Lọc máy')">
          <el-option :label="t('Tất cả máy')" value="all"/><el-option :label="t('Đang cảnh báo')" value="alert"/>
          <el-option :label="t('Có mức riêng')" value="override"/><el-option :label="t('Lỗi áp dụng')" value="error"/>
        </el-select>
      </div>
    </div>
    <div class="machine heading"><span>{{t('Máy và nhân viên')}}</span><span>{{t('Tốc độ (Mbps)')}}</span><span>{{t('Hôm nay')}}</span><span>{{t('Kết nối và tải lên')}}</span><span>{{t('Thao tác')}}</span></div>
    <div v-if="!filtered.length" class="empty">{{t(rows.length?'Không có máy phù hợp.':'Chưa có thiết bị gửi dữ liệu.')}}</div>
    <article v-for="r in filtered" :key="r.id" class="machine row" :class="{picked:r.id===selectedId}" @click="emit('select',r)">
      <div class="identity">
        <button @click.stop="emit('select',r)"><i :class="{online:r.status==='ONLINE'}"></i>{{r.hostname}} <ChevronRight :size="14"/></button>
        <div v-if="r.employeeLabel" class="person">{{r.employeeLabel}}</div>
        <LanAddresses :device="r"/>
      </div>
      <div class="num speeds">
        <small class="caption">{{t('Tốc độ (Mbps)')}}</small>
        <template v-if="freshSample(r)"><span><ArrowDown :size="14"/>{{rate(r.rxBytesPerSec)}}</span><span><ArrowUp :size="14"/>{{rate(r.txBytesPerSec)}}</span></template>
        <span v-else>—</span>
        <small>{{time(r.lastSampleAt)}}</small>
      </div>
      <div>
        <small class="caption">{{t('Hôm nay')}}</small>
        <b class="num">{{bytes((r.todayRxBytes||0)+(r.todayTxBytes||0))}}</b>
        <small v-if="freshSample(r)&&r.currentApps?.length">{{t('{app} · hiện tại',{app:appLabel(r.currentApps[0].name)})}}</small>
        <small v-if="hasAlert(r.id)" class="problem">{{t('Vượt ngưỡng')}}</small>
      </div>
      <div class="state">
        <span class="pill" :class="r.isManagementServer?'accent':r.blockState==='error'||(r.blockState==='applied'&&r.networkBlocked)?'bad':r.blockState==='applied'?'ok':r.blockState==='pending'?'warn':'mute'">{{connection(r)}}</span>
        <small v-if="r.networkBlocked&&r.blockState!=='applied'">{{t('Đã yêu cầu chặn')}}</small>
        <div class="limit-label">{{qos(r)}}</div>
        <small v-if="!r.isManagementServer" :class="{problem:r.qosState==='error'}">QoS · {{r.qosState==='applied'?t('Đã xác nhận'):stateLabel(r.qosState)}}</small>
        <small v-if="isError(r)" class="problem">{{r.blockError||r.qosError}}</small>
      </div>
      <div class="tools" @click.stop>
        <el-button size="small" @click="edit(r)">{{t('Cài đặt')}}</el-button>
        <el-button v-if="!r.isManagementServer" size="small" plain :type="r.networkBlocked?'success':'danger'" :disabled="busy||(!r.networkBlocked&&!r.canBlock)" @click="toggle(r)">{{t(r.networkBlocked?'Mở mạng':'Chặn mạng')}}</el-button>
      </div>
    </article>
  </section>

  <el-dialog v-model="commonOpen" :title="t('Cài đặt mạng chung')" width="min(490px, 94vw)" :close-on-click-modal="false">
    <p class="help">{{t('Mỗi máy dùng mức chung sẽ có cùng giới hạn tải lên. Máy chủ IT và máy đặt riêng được miễn áp dụng mức chung.')}}</p>
    <div class="field"><span>{{t('Mức tải lên (Mbps)')}}</span><el-input-number v-model="common.uploadMbps" :aria-label="t('Mức tải lên chung')" :min="0" :max="10000" :step="1" step-strictly/></div>
    <p class="help">{{t('Nhập 0 để bỏ giới hạn. QoS áp dụng cho lưu lượng gửi đi, kể cả LAN. Các chính sách Windows khác có thể ảnh hưởng tốc độ thực tế.')}}</p>
    <h4>{{t('Cảnh báo theo tốc độ trung bình 1 phút')}}</h4>
    <div class="field"><span>{{t('Tải xuống (Mbps)')}}</span><el-input-number v-model="common.alertDownloadMbps" :aria-label="t('Cảnh báo tải xuống')" :min="0" :max="10000" step-strictly/></div>
    <div class="field"><span>{{t('Tải lên (Mbps)')}}</span><el-input-number v-model="common.alertUploadMbps" :aria-label="t('Cảnh báo tải lên')" :min="0" :max="10000" step-strictly/></div>
    <p class="help">{{t('Nhập 0 để tắt từng cảnh báo. Cảnh báo chỉ hiển thị trên web. Tải xuống chưa có giới hạn tốc độ.')}}</p>
    <p v-if="error" class="problem">{{error}}</p>
    <template #footer><el-button @click="commonOpen=false">{{t('Hủy')}}</el-button><el-button type="primary" :loading="busy" @click="saveCommon">{{t('Lưu cài đặt')}}</el-button></template>
  </el-dialog>

  <el-dialog v-model="editOpen" :title="t('Cài đặt · {host}',{host:selected?.hostname||''})" width="min(470px, 94vw)" :close-on-click-modal="false">
    <template v-if="selected">
      <LanAddresses :device="selected"/>
      <h4>{{t('Tên hoặc mã nhân viên')}} <small>{{t('(tùy chọn)')}}</small></h4>
      <el-input v-model="employee" clearable maxlength="80" :placeholder="t('Để trống để chỉ dùng tên máy')"/>
      <p class="help">{{t('Nhãn giúp IT nhận diện máy. Lịch sử lưu lượng vẫn gắn với thiết bị.')}}</p>
      <template v-if="!selected.isManagementServer">
        <h4>{{t('Giới hạn tải lên')}}</h4>
        <el-radio-group v-model="choice" class="choices">
          <el-radio value="inherit">{{t('Theo mức chung · {cap}',{cap:cap(settings?.uploadMbps||0)})}}</el-radio>
          <el-radio value="custom">{{t('Đặt mức riêng')}}</el-radio>
          <el-radio value="free">{{t('Không giới hạn')}}</el-radio>
        </el-radio-group>
        <div v-if="choice==='custom'" class="field">{{t('Mức riêng (Mbps)')}}<el-input-number v-model="custom" :aria-label="t('Mức tải lên riêng')" :min="1" :max="10000" step-strictly/></div>
        <div class="help">{{t('Agent xác nhận lần cuối · {t}',{t:time(selected.networkReportedAt)})}}</div>
        <p v-if="selected.blockError" class="problem">{{selected.blockError}}</p>
        <p v-if="selected.qosError" class="problem">{{selected.qosError}}</p>
      </template>
      <p v-else class="help">{{t('Máy chủ IT được miễn giới hạn và chặn mạng.')}}</p>
    </template>
    <p v-if="error" class="problem">{{error}}</p>
    <template #footer><el-button @click="editOpen=false">{{t('Hủy')}}</el-button><el-button type="primary" :loading="busy" :disabled="!selected" @click="saveDevice">{{t('Lưu cho máy')}}</el-button></template>
  </el-dialog>

  <el-dialog v-model="alertsOpen" :title="t('Cảnh báo trong 24 giờ')" width="min(560px, 94vw)">
    <p class="help">{{t('Tối đa 200 cảnh báo gần nhất. Các mẫu liên tiếp vượt ngưỡng được gộp lại. Mỗi dòng hiển thị số đo gần nhất của đợt đó.')}}</p>
    <div v-if="!alerts.length" class="empty">{{t('Chưa có cảnh báo.')}}</div>
    <button v-for="a in alerts" :key="a.id" class="history" @click="seeAlert(a.deviceId)">
      <span><b>{{a.device.hostname}}</b> {{a.device.employeeLabel}}<small>{{t('{dir} {mbps} Mbps · ngưỡng {th} Mbps',{dir:t(a.direction==='upload'?'Tải lên':'Tải xuống'),mbps:a.measuredMbps,th:a.thresholdMbps})}}</small></span>
      <span><span class="pill" :class="a.active?'warn':'mute'">{{t(a.active?'Đang vượt':'Đã ghi nhận')}}</span><small>{{time(a.lastSeenAt)}}</small></span>
    </button>
  </el-dialog>
</template>

<style scoped>
h3,h4,p {margin:0}
h3{font-size:16px}
h4{margin:18px 0 8px}
small,.info,.policy-head p,.help {display:block;color:var(--ink-3);font-size:12px;line-height:1.55;margin-top:4px}
.policy-head,.field,.history {display:flex;align-items:center;justify-content:space-between;gap:12px;flex-wrap:wrap}
.panel-actions :deep(.el-button + .el-button),.tools :deep(.el-button + .el-button){margin-left:0}
.totals{display:grid;grid-template-columns:repeat(3,1fr);margin-top:15px;padding:13px 16px;gap:10px;background:var(--surface-2);border-radius:10px;border:1px solid var(--line-2)}
.totals span{font-size:12px;color:var(--ink-2)}
.totals strong{display:block;font-size:16px;margin-top:3px;font-weight:600}
.totals div+div {padding-left:18px;border-left:1px solid var(--line)}
.totals div:first-child strong,.speeds svg,.identity button:hover{color:var(--accent)}
.filters{display:flex;gap:8px;flex-wrap:wrap;max-width:100%}
.filters .el-input{width:285px;max-width:100%}
.filters .el-select{width:162px}
.machine{display:grid;grid-template-columns:minmax(170px,1.55fr) minmax(105px,.85fr) minmax(115px,.9fr) minmax(154px,1.25fr) 104px;align-items:center;gap:12px;padding:14px 10px;overflow-wrap:anywhere;font-size:13px}
.machine>div{min-width:0}
.heading{font-size:12px;color:var(--ink-2);font-weight:600;background:var(--surface-2);margin-top:18px;padding-block:10px;border-radius:8px}
.row{cursor:pointer;border-bottom:1px solid var(--line-2)}
.row:last-child{border:0}
.row:hover,.picked,.history:hover{background:var(--accent-soft)}
.identity button,.warning-line,.history {font:inherit;color:inherit;background:none;border:0;padding:0;cursor:pointer;text-align:left}
.identity button,.speeds span,.warning-line {display:flex;align-items:center;gap:6px}
.identity button{font-weight:600;max-width:100%}
.identity i {width:8px;height:8px;border-radius:50%;background:var(--side-mute);flex:none}
.identity i.online{background:var(--ok)}
.person,.limit-label{margin-top:4px;font-size:12px;color:var(--ink-2)}
.speeds span{font-weight:500;margin-bottom:2px}
.tools{display:flex;flex-direction:column;gap:6px}
.warning-line{margin-top:8px;background:var(--warn-soft);color:var(--warn);font-size:13px;border-radius:8px;padding:9px 12px;width:100%;overflow-wrap:anywhere}
.warning-line svg{flex:none}
.problem{color:var(--bad);font-size:12px}
.info,.field{margin-top:14px}
.field{margin-bottom:10px}
.choices{display:flex;flex-direction:column;align-items:flex-start}
.help{font-size:13px;color:var(--ink-2)}
.history{width:100%;border-bottom:1px solid var(--line);padding:14px 4px;overflow-wrap:anywhere}
.caption{display:none}
@media(max-width:940px){
  .machine{grid-template-columns:1fr 1fr;gap:12px;border:1px solid var(--line)!important;padding:12px;border-radius:12px;margin-top:12px}
  .identity,.state,.tools{grid-column:1/-1}
  .tools{flex-direction:row}
  .tools .el-button{flex:1}
  .heading{display:none}
  .caption{display:block;margin-bottom:4px}
  .filters{width:100%}
  .filters .el-input{width:100%;flex:1 1 245px}
  .filters .el-select{flex:1 1 155px}
}
@media(max-width:620px){
  .totals{grid-template-columns:1fr;padding:10px}
  .totals div,.totals div+div{display:flex;align-items:center;justify-content:space-between;gap:8px;padding:0;border:0}
  .totals strong{font-size:13px;margin:0}
  .panel-actions{gap:6px}
  .panel-actions .el-button{padding-inline:8px;font-size:12px}
}
</style>
