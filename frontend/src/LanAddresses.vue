<script setup lang="ts">
import { computed } from 'vue';
import { t } from './i18n';

type Address = { ip: string; subnet: string };
const props = defineProps<{ device: { ipAddress?: string | null; lanNetworks?: Address[] | null } }>();
const addresses = computed(() => props.device.lanNetworks ??
  (props.device.ipAddress ? [{ ip: props.device.ipAddress, subnet: '' }] : []));
</script>

<template>
  <div v-if="addresses.length" class="stack lan-addresses">
    <div v-for="item in addresses" :key="item.ip" class="lan-pair mono">
      <span :title="t('Địa chỉ IP LAN')">{{item.ip}}</span>
      <span v-if="item.subnet" class="lan-range" :title="t('Dải mạng LAN')">{{item.subnet}}</span>
      <span v-else class="muted">{{t('Chưa rõ dải LAN')}}</span>
    </div>
  </div>
  <span v-else class="cell-sub">{{t('Chưa có IP LAN')}}</span>
</template>

<style scoped>
.lan-addresses { margin-top: 2px; }
.lan-pair { display: flex; align-items: baseline; flex-wrap: wrap; gap: 1px 10px; font-size: 12px; color: var(--ink-2); }
.lan-range { color: var(--accent-ink); background: var(--accent-soft); padding: 0 5px; border-radius: 5px; }
</style>
