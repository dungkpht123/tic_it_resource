import { isIPv4 } from 'node:net';

type LanReport = { ipAddress?: string | null; lanNetworks?: unknown };

// Recompute the network address from the IP and prefix reported by this adapter.
function subnetFor(ip: string, cidr: unknown) {
  const match = typeof cidr === 'string' && /^([\d.]+)\/(\d{1,2})$/.exec(cidr);
  if (!match || !isIPv4(match[1])) return '';
  const prefix = Number(match[2]);
  if (prefix > 32) return '';
  const mask = prefix === 0 ? 0 : 0xffffffff << (32 - prefix);
  const network = ip.split('.').map((v, i) => Number(v) & (mask >>> (24 - 8 * i))).join('.');
  return `${network}/${prefix}`;
}

export function deviceLan(report: LanReport) {
  // An empty list means the adapters disconnected. Only fall back to a single IP for older agents.
  const rows = Array.isArray(report.lanNetworks) ? report.lanNetworks : [{ ip: report.ipAddress }];
  const lanNetworks: { ip: string; subnet: string }[] = [];
  const seen = new Set<string>();
  for (const row of rows.slice(0, 64)) {
    const ip = row?.ip;
    if (typeof ip !== 'string' || !isIPv4(ip) || /^(0\.|127\.|169\.254\.)/.test(ip) || seen.has(ip)) continue;
    // Older versions included virtual adapters and their names in each heartbeat.
    if (typeof row.name === 'string' && /vethernet|virtual|vmware|vpn|wireguard|loopback|wintun|tap-windows/i.test(row.name)) continue;
    lanNetworks.push({ ip, subnet: subnetFor(ip, row.subnet) });
    seen.add(ip);
    if (lanNetworks.length === 16) break;
  }
  return { ipAddress: lanNetworks[0]?.ip ?? null, lanNetworks };
}
