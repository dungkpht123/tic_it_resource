<script setup lang="ts">
// Stacked column chart for network traffic: download (bottom) + upload (top) on ONE byte axis,
// with nice round ticks, a peak label, hover/focus tooltip and a table view twin.
import { computed, ref, watch, onMounted, onUnmounted } from 'vue';
import { t } from './i18n';

export type TrafficRow = { key: string; label: string; full: string; rx: number; tx: number };
const props = defineProps<{ title: string; subtitle?: string; rows: TrafficRow[]; emptyText?: string }>();

const PLOT_HEIGHT = 180;
const UNITS = ['B', 'KB', 'MB', 'GB', 'TB'];
const showTable = ref(false);
// Plot width drives label thinning and tooltip placement, so the chart reads the same on a phone and a wide screen.
const plotEl = ref<HTMLElement | null>(null);
const plotWidth = ref(800);
let observer: ResizeObserver | undefined;
onMounted(() => { observer = new ResizeObserver(e => { plotWidth.value = e[0].contentRect.width || plotWidth.value; }); if (plotEl.value) observer.observe(plotEl.value); });
// The plot only exists while there is data and the table view is off, so follow it as it appears/disappears.
watch(plotEl, (el, old) => { if (old) observer?.unobserve(old); if (el) observer?.observe(el); }, { flush: 'post' });
onUnmounted(() => observer?.disconnect());
const narrow = computed(() => plotWidth.value < 480);
const active = ref<number | null>(null);

function formatBytes(n: number) {
  if (!n) return '0 B';
  let value = n;
  let i = 0;
  while (value >= 1024 && i < UNITS.length - 1) { value /= 1024; i++; }
  return `${value.toFixed(i ? 1 : 0)} ${UNITS[i]}`;
}

const total = (r: TrafficRow) => r.rx + r.tx;
const hasData = computed(() => props.rows.some(r => total(r) > 0));

// Y scale: pick a 1024-based unit, then a 1/2/2.5/5 step so there are about 4 gridlines.
const scale = computed(() => {
  const max = Math.max(0, ...props.rows.map(total));
  if (!max) return { top: 1, ticks: [] as { value: number; label: string }[] };
  let k = 0;
  while (max / 1024 ** k >= 1024 && k < UNITS.length - 1) k++;
  const div = 1024 ** k;
  const raw = max / div / 4;
  const pow = 10 ** Math.floor(Math.log10(raw));
  const step = [1, 2, 2.5, 5, 10].map(m => m * pow).find(s => s >= raw)!;
  const top = Math.ceil(max / div / step) * step;
  const ticks = [];
  for (let i = 0; i * step <= top + 1e-9; i++) {
    const v = +(i * step).toFixed(6);
    ticks.push({ value: v * div, label: `${v} ${UNITS[k]}` });
  }
  return { top: top * div, ticks };
});

const peakIndex = computed(() => {
  let best = -1;
  props.rows.forEach((r, i) => { if (total(r) > 0 && (best < 0 || total(r) > total(props.rows[best]))) best = i; });
  return best;
});

// Non-zero values keep at least 2px so they stay visible; zero draws nothing.
const px = (v: number) => (v > 0 ? Math.max(2, Math.round((v / scale.value.top) * PLOT_HEIGHT)) : 0);
// About 38px per label; counted back from the last column so "now"/"today" always keeps its label.
const labelStep = computed(() => Math.max(1, Math.ceil((props.rows.length * 38) / Math.max(1, plotWidth.value))));
const showLabel = (i: number) => (props.rows.length - 1 - i) % labelStep.value === 0;
const tooltipStyle = computed(() => {
  if (active.value === null) return {};
  if (narrow.value) return { left: '50%', transform: 'translateX(-50%)' };
  const n = props.rows.length;
  const center = ((active.value + 0.5) / n) * 100;
  // Sit beside the hovered column (right of it in the left half, left of it in the right half), never on top of it.
  return { left: `${center}%`, transform: active.value < n / 2 ? 'translateX(18px)' : 'translateX(calc(-100% - 18px))' };
});
</script>

<template>
  <figure class="tc">
    <figcaption class="tc-head">
      <div>
        <h4>{{ title }}</h4>
        <p v-if="subtitle">{{ subtitle }}</p>
      </div>
      <div class="tc-tools">
        <span class="tc-legend"><i class="sw rx"></i>{{ t('Tải xuống') }}</span>
        <span class="tc-legend"><i class="sw tx"></i>{{ t('Tải lên') }}</span>
        <el-button size="small" text type="primary" @click="showTable = !showTable">{{ showTable ? t('Xem biểu đồ') : t('Xem bảng') }}</el-button>
      </div>
    </figcaption>

    <el-table v-if="showTable" :data="rows" size="small" stripe max-height="320">
      <el-table-column prop="full" :label="t('Thời gian')" min-width="180" />
      <el-table-column :label="t('Tải xuống')"><template #default="s">{{ formatBytes(s.row.rx) }}</template></el-table-column>
      <el-table-column :label="t('Tải lên')"><template #default="s">{{ formatBytes(s.row.tx) }}</template></el-table-column>
      <el-table-column :label="t('Tổng')"><template #default="s"><b>{{ formatBytes(s.row.rx + s.row.tx) }}</b></template></el-table-column>
    </el-table>

    <div v-else-if="!hasData" class="tc-empty" :style="{ height: PLOT_HEIGHT + 46 + 'px' }">{{ emptyText || t('Chưa có dữ liệu lưu lượng trong khoảng này') }}</div>

    <div v-else class="tc-body">
      <div class="tc-axis" :style="{ height: PLOT_HEIGHT + 'px' }">
        <span v-for="t in scale.ticks" :key="t.value" :style="{ bottom: (t.value / scale.top) * PLOT_HEIGHT + 'px' }">{{ t.label }}</span>
      </div>
      <div ref="plotEl" class="tc-plot">
        <div class="tc-grid" :style="{ height: PLOT_HEIGHT + 'px' }">
          <i v-for="t in scale.ticks" :key="t.value" :class="{ base: t.value === 0 }" :style="{ bottom: (t.value / scale.top) * PLOT_HEIGHT + 'px' }"></i>
        </div>
        <div class="tc-cols" :style="{ height: PLOT_HEIGHT + 'px' }" @mouseleave="active = null">
          <div v-for="(r, i) in rows" :key="r.key" class="tc-slot" :class="{ on: active === i }" tabindex="0"
               :aria-label="t('{name}: tải xuống {rx}, tải lên {tx}', { name: r.full, rx: formatBytes(r.rx), tx: formatBytes(r.tx) })"
               @mouseenter="active = i" @focus="active = i" @blur="active = null">
            <span v-if="i === peakIndex" class="tc-peak" :style="{ bottom: px(r.rx) + px(r.tx) + (r.rx && r.tx ? 2 : 0) + 4 + 'px' }">{{ formatBytes(total(r)) }}</span>
            <div class="tc-stack" :class="{ split: r.rx > 0 && r.tx > 0 }">
              <b v-if="r.tx" class="tx" :style="{ height: px(r.tx) + 'px' }"></b>
              <b v-if="r.rx" class="rx" :style="{ height: px(r.rx) + 'px' }"></b>
            </div>
          </div>
        </div>
        <div class="tc-x">
          <span v-for="(r, i) in rows" :key="r.key">{{ showLabel(i) ? r.label : '' }}</span>
        </div>
        <div v-if="active !== null" class="tc-tip" :style="tooltipStyle">
          <div class="tc-tip-title">{{ rows[active].full }}</div>
          <div class="tc-tip-row"><i class="key rx"></i><b>{{ formatBytes(rows[active].rx) }}</b><span>{{ t('Tải xuống') }}</span></div>
          <div class="tc-tip-row"><i class="key tx"></i><b>{{ formatBytes(rows[active].tx) }}</b><span>{{ t('Tải lên') }}</span></div>
          <div class="tc-tip-total">{{ t('Tổng') }} <b>{{ formatBytes(total(rows[active])) }}</b></div>
        </div>
      </div>
    </div>
  </figure>
</template>

<style scoped>
.tc { margin: 0 0 22px; --rx: #257de0; --tx: #f47230; --ink: #0f1f1d; --ink-2: #788885; --grid: #edf1f0; --base: #c5cfcc; }
.tc-head { display: flex; flex-wrap: wrap; justify-content: space-between; align-items: flex-end; gap: 8px 12px; margin-bottom: 10px; }
.tc-head h4 { margin: 0; font-size: 14px; font-weight: 600; color: var(--ink); }
.tc-head p { margin: 3px 0 0; font-size: 12px; color: var(--ink-2); }
.tc-tools { display: flex; align-items: center; gap: 14px; font-size: 12px; color: var(--ink-2); }
.tc-legend { display: inline-flex; align-items: center; gap: 6px; }
.sw { width: 10px; height: 10px; border-radius: 2px; display: inline-block; }
.sw.rx, .tc-stack .rx { background: var(--rx); }
.sw.tx, .tc-stack .tx { background: var(--tx); }
.tc-empty { display: flex; align-items: center; justify-content: center; color: var(--ink-2); font-size: 13px; border: 1px dashed var(--grid); border-radius: 10px; }
.tc-body { display: flex; gap: 8px; }
.tc-axis { position: relative; width: 64px; flex: none; margin-top: 22px; }
.tc-axis span { position: absolute; right: 0; transform: translateY(50%); font-size: 11px; color: var(--ink-2); font-variant-numeric: tabular-nums; white-space: nowrap; }
.tc-plot { position: relative; flex: 1; min-width: 0; padding-top: 22px; }
.tc-grid { position: absolute; left: 0; right: 0; top: 22px; pointer-events: none; }
.tc-grid i { position: absolute; left: 0; right: 0; height: 1px; background: var(--grid); }
.tc-grid i.base { background: var(--base); }
.tc-cols { position: relative; display: flex; align-items: flex-end; }
.tc-slot { position: relative; flex: 1; height: 100%; display: flex; align-items: flex-end; justify-content: center; outline: none; border-radius: 6px 6px 0 0; cursor: default; }
.tc-slot.on { background: rgba(15, 118, 110, 0.07); }
.tc-slot:focus-visible { box-shadow: inset 0 0 0 2px rgba(37, 125, 224, 0.45); }
.tc-stack { width: min(24px, 62%); display: flex; flex-direction: column; }
.tc-stack.split { gap: 2px; }
.tc-stack b { display: block; width: 100%; }
.tc-stack b:first-child { border-radius: 4px 4px 0 0; }
.tc-slot.on .tc-stack b { filter: brightness(1.1); }
.tc-peak { position: absolute; left: 50%; transform: translateX(-50%); font-size: 11px; font-weight: 600; color: var(--ink); white-space: nowrap; pointer-events: none; }
.tc-x { display: flex; margin-top: 6px; }
.tc-x span { flex: 1; text-align: center; font-size: 11px; color: var(--ink-2); white-space: nowrap; font-variant-numeric: tabular-nums; }
.tc-tip { position: absolute; top: 0; z-index: 5; min-width: 170px; padding: 10px 12px; background: #fff; border: 1px solid #e3e9f1; border-radius: 10px; box-shadow: 0 8px 24px rgba(29, 53, 87, 0.14); pointer-events: none; font-size: 12px; color: var(--ink-2); }
.tc-tip-title { color: var(--ink); font-weight: 600; margin-bottom: 6px; white-space: nowrap; }
.tc-tip-row { display: flex; align-items: center; gap: 8px; margin: 3px 0; white-space: nowrap; }
.tc-tip-row b { color: var(--ink); min-width: 64px; font-variant-numeric: tabular-nums; }
.key { width: 12px; height: 2px; border-radius: 1px; display: inline-block; }
.key.rx { background: var(--rx); }
.key.tx { background: var(--tx); }
.tc-tip-total { margin-top: 6px; padding-top: 6px; border-top: 1px solid #eef2f7; }
.tc-tip-total b { color: var(--ink); margin-left: 4px; }
@media (max-width: 760px) { .tc-axis { width: 46px; } .tc-axis span, .tc-x span { font-size: 10px; } .tc-tools { gap: 10px; } }
</style>
