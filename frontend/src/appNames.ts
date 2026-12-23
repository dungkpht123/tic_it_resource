// Friendly names for common process images, so IT reads "Google Chrome" instead of "chrome.exe".
// Unknown processes keep their image name. Labels are passed through t() at display time.
import { t } from './i18n';
const KNOWN: Record<string, string> = {
  'chrome.exe': 'Google Chrome',
  'msedge.exe': 'Microsoft Edge',
  'firefox.exe': 'Firefox',
  'zalo.exe': 'Zalo',
  'telegram.exe': 'Telegram',
  'ms-teams.exe': 'Microsoft Teams',
  'teams.exe': 'Microsoft Teams',
  'outlook.exe': 'Outlook',
  'olk.exe': 'Outlook',
  'onedrive.exe': 'OneDrive',
  'wechat.exe': 'WeChat',
  'weixin.exe': 'WeChat',
  'teamviewer.exe': 'TeamViewer',
  'teamviewer_service.exe': 'TeamViewer',
  'idman.exe': 'Internet Download Manager',
  'svchost.exe': 'Dịch vụ Windows (svchost)',
  'system': 'Windows (System)',
};

export function appLabel(name: string) {
  const known = KNOWN[name.toLowerCase()];
  return known ? t(known) : name;
}
