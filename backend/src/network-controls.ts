import type { Device, NetworkSettings, Prisma, PrismaClient, NetworkSample } from '@prisma/client';

type Target = Pick<Device, 'networkRevision'|'networkBlocked'|'uploadOverrideMbps'>;
type ReportedDevice = Target & Pick<Device, 'networkReport'|'networkReportedAt'|'status'>;
type Sample = Pick<NetworkSample, 'receivedAt'|'receivedBytes'|'sentBytes'>;

export const defaultSettings: NetworkSettings = {
  id: 1, uploadMbps: 0, alertDownloadMbps: 50, alertUploadMbps: 20, revision: 0,
};

export async function getSettings(db: PrismaClient | Prisma.TransactionClient) {
  return await db.networkSettings.findUnique({ where: { id: 1 } }) ?? defaultSettings;
}

export function policyFor(d: Target, settings: NetworkSettings, server: boolean) {
  const inherited = d.uploadOverrideMbps === null;
  const uploadMbps = server ? 0 : (d.uploadOverrideMbps ?? settings.uploadMbps);
  const networkBlocked = !server && d.networkBlocked;
  const version = [inherited ? settings.revision : 0, d.networkRevision, +networkBlocked, uploadMbps].join('.');
  return { networkBlocked, uploadMbps, version };
}

export function policyView(d: ReportedDevice, settings: NetworkSettings, server: boolean, now = Date.now()) {
  const target = policyFor(d, settings, server);
  const report = d.networkReport as { version: string; blockError?: string; qosError?: string } | null;
  const fresh = d.networkReportedAt && now - d.networkReportedAt.getTime() < 90000;
  const current = server ? 'protected' : d.status !== 'ONLINE' ? 'offline' :
    !report ? 'unconfirmed' : !fresh ? 'stale' : report.version !== target.version ? 'pending' : 'applied';
  const applied = current === 'applied';
  return {
    ...target, uploadOverrideMbps: d.uploadOverrideMbps, networkReportedAt: d.networkReportedAt,
    blockState: applied && report?.blockError ? 'error' : current,
    qosState: applied && report?.qosError ? 'error' : current,
    blockError: applied ? report?.blockError : undefined,
    qosError: applied ? report?.qosError : undefined,
    canBlock: !server && !!report && !!fresh && d.status === 'ONLINE',
  };
}

// Newest first. Weight the partial interval at the start of the minute.
// Missing samples after a disconnect must not be interpreted as a burst.
export function minuteRates(samples: Sample[]) {
  let left = 60000, rx = 0, tx = 0;
  for (let i = 0; i + 1 < samples.length && left > 0; i++) {
    const s = samples[i];
    const ms = s.receivedAt.getTime() - samples[i + 1].receivedAt.getTime();
    if (ms < 1000 || ms > 45000) return null;
    const used = Math.min(ms, left);
    rx += Number(s.receivedBytes) * used / ms;
    tx += Number(s.sentBytes) * used / ms;
    left -= used;
  }
  if (left) return null;
  return { download: rx * 8 / 60e6, upload: tx * 8 / 60e6 };
}

export async function recordAlerts(db: PrismaClient, deviceId: string, now: Date) {
  const settings = await getSettings(db);
  if (!settings.alertDownloadMbps && !settings.alertUploadMbps) return;
  const samples = await db.networkSample.findMany({
    where: { deviceId, receivedAt: { lte: now, gte: new Date(now.getTime() - 105000) } },
    select: { receivedAt:true, receivedBytes:true, sentBytes:true }, orderBy:{receivedAt:'desc'}, take: 10,
  });
  const rates = minuteRates(samples);
  const keys = ['download', 'upload'].map(direction => deviceId + ':' + direction);
  const active = await db.networkAlert.findMany({where:{activeKey:{in:keys}}});
  for (const direction of ['download', 'upload'] as const) {
    const thresholdMbps = direction === 'download' ? settings.alertDownloadMbps : settings.alertUploadMbps;
    const rate = rates?.[direction] ?? 0;
    const activeKey = deviceId + ':' + direction;
    const previous = active.find(a => a.activeKey === activeKey);
    const high = thresholdMbps > 0 && rate > thresholdMbps;
    if (previous && (!high || previous.thresholdMbps !== thresholdMbps || now.getTime()-previous.lastSeenAt.getTime() > 60000)) {
      await db.networkAlert.updateMany({where:{id:previous.id,activeKey},data:{activeKey:null}});
    }
    if (!high) continue;
    const reading = { measuredMbps: Number(rate.toFixed(2)), lastSeenAt: now };
    await db.networkAlert.upsert({
      where:{activeKey},
      create:{deviceId, direction, activeKey, thresholdMbps, startedAt:now, ...reading},
      update:reading,
    });
  }
}
