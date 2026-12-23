<script setup lang="ts">
// Ranked list of applications by network use: one stacked bar per app (download + upload) on a shared scale,
// with the numbers written beside it, so the list doubles as its own table view.
import { computed } from 'vue';
import { appLabel } from './appNames';
import { t } from './i18n';

export type AppTrafficRow = { name: string; rx: number; tx: number; note?: string };
const props = defineProps<{ title: string; subtitle?: string; rows: AppTrafficRow[]; rate?: boolean; emptyText?: string }>();

const UNITS = ['B', 'KB', 'MB', 'GB', 'TB'];
function formatBytes(n: number) {
  if (!n) return '0 B';
  let value = n;
  let i = 0;
  while (value >= 1024 && i < UNITS.length - 1) { value /= 1024; i++; }
  return `${value.toFixed(i ? 1 : 0)} ${UNITS[i]}`;
}
const fmt = (n: number) => formatBytes(n) + (props.rate ? '/s' : '');
const max = computed(() => Math.max(1, ...props.rows.map(r => r.rx + r.tx)));
// Percent of the track; a non-zero value keeps a sliver so it stays visible.
const pct = (v: number) => (v > 0 ? Math.max(0.6, (v / max.value) * 100) : 0);
</script>

<template>
  <section class="at">
    <header class="at-head">
      <div>
        <h4>{{ title }}</h4>
        <p v-if="subtitle">{{ subtitle }}</p>
      </div>
      <div class="at-legend"><span><i class="sw rx"></i>{{ t('Tải xuống') }}</span><span><i class="sw tx"></i>{{ t('Tải lên') }}</span></div>
    </header>
    <div v-if="!rows.length" class="at-empty">{{ emptyText || t('Chưa có dữ liệu') }}</div>
    <ol v-else class="at-list">
      <li v-for="(r, i) in rows" :key="r.name">
        <span class="at-rank">{{ i + 1 }}</span>
        <div class="at-name" :title="r.name">
          <b>{{ appLabel(r.name) }}</b>
          <small v-if="appLabel(r.name) !== r.name || r.note">{{ appLabel(r.name) !== r.name ? r.name : '' }}{{ appLabel(r.name) !== r.name && r.note ? ' · ' : '' }}{{ r.note }}</small>
        </div>
        <div class="at-track" role="img" :aria-label="t('{name}: tải xuống {rx}, tải lên {tx}', { name: appLabel(r.name), rx: fmt(r.rx), tx: fmt(r.tx) })">
          <i v-if="r.rx" class="rx" :style="{ width: pct(r.rx) + '%' }"></i>
          <i v-if="r.tx" class="tx" :style="{ width: pct(r.tx) + '%' }"></i>
        </div>
        <div class="at-val">
          <b>{{ fmt(r.rx + r.tx) }}</b>
          <small>↓ {{ fmt(r.rx) }} · ↑ {{ fmt(r.tx) }}</small>
        </div>
      </li>
    </ol>
  </section>
</template>

<style scoped>
/* Container query: the list sits full-width or in a half-width column, so it adapts to its own width, not the screen. */
.at { container-type: inline-size; --rx: #257de0; --tx: #f47230; --ink: #0f1f1d; --ink-2: #788885; --line: #edf1f0; }
.at-head { display: flex; flex-wrap: wrap; justify-content: space-between; align-items: flex-end; gap: 8px 12px; margin-bottom: 10px; }
.at-head > div:first-child { min-width: 0; flex: 1 1 240px; }
.at-head h4 { margin: 0; font-size: 14px; font-weight: 600; color: var(--ink); }
.at-head p { margin: 3px 0 0; font-size: 12px; color: var(--ink-2); }
.at-legend { display: flex; gap: 14px; font-size: 12px; color: var(--ink-2); white-space: nowrap; }
.at-legend span { display: inline-flex; align-items: center; gap: 6px; }
.sw { width: 10px; height: 10px; border-radius: 2px; display: inline-block; }
.sw.rx, .at-track .rx { background: var(--rx); }
.sw.tx, .at-track .tx { background: var(--tx); }
.at-empty { padding: 26px 16px; text-align: center; color: var(--ink-2); font-size: 13px; border: 1px dashed #e1e7e5; border-radius: 10px; }
.at-list { list-style: none; margin: 0; padding: 0; }
.at-list li { display: grid; grid-template-columns: 22px minmax(150px, 300px) minmax(0, 1fr) 150px; grid-template-areas: 'rank name track val'; align-items: center; gap: 4px 12px; padding: 8px 0; border-bottom: 1px solid var(--line); }
.at-list li:last-child { border-bottom: 0; }
.at-rank { grid-area: rank; font-size: 12px; color: var(--ink-2); text-align: right; font-variant-numeric: tabular-nums; }
.at-name { grid-area: name; min-width: 0; }
.at-name b { display: block; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; font-size: 13px; color: var(--ink); font-weight: 600; }
.at-name small { display: block; font-size: 11px; color: var(--ink-2); margin-top: 2px; }
.at-track { grid-area: track; display: flex; gap: 2px; height: 12px; min-width: 0; }
.at-track i { display: block; height: 100%; min-width: 2px; }
.at-track i:last-child { border-radius: 0 4px 4px 0; }
.at-val { grid-area: val; text-align: right; font-variant-numeric: tabular-nums; }
.at-val b { display: block; font-size: 13px; color: var(--ink); }
.at-val small { font-size: 11px; color: var(--ink-2); white-space: nowrap; }
@container (max-width: 560px) {
  .at-list li { grid-template-columns: 22px minmax(0, 1fr) auto; grid-template-areas: 'rank name val' '. track track'; }
  .at-track { height: 8px; margin-top: 4px; }
}
</style>
