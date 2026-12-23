// Node 22.18+ or "node -r ts-node/register --test test/lan.test.cjs" on Node 20.
const { test } = require('node:test');
const assert = require('node:assert/strict');
const { deviceLan } = require('../src/lan.ts');

test('preserves each IP and its own prefix, including non-octet subnet masks', () => {
  const lanNetworks = [
    { ip: '192.168.11.24', subnet: '192.168.11.0/24' },
    { ip: '10.43.7.255', subnet: '10.43.4.0/22' },
    { ip: '172.16.1.159', subnet: '172.16.1.128/26' },
  ];
  assert.deepEqual(deviceLan({ lanNetworks }), { ipAddress: lanNetworks[0].ip, lanNetworks });
});

test('recomputes the network from the current IP and handles invalid or missing masks', () => {
  const lanNetworks = deviceLan({ lanNetworks: [
    { ip: '10.8.3.19', subnet: '10.7.0.0/16' },
    { ip: '10.9.3.19', subnet: '10.9.0.0/33' },
  ] }).lanNetworks;
  assert.deepEqual(lanNetworks.map(n => n.subnet), ['10.8.0.0/16', '']);
  assert.deepEqual(deviceLan({ ipAddress: '192.168.2.3' }).lanNetworks, [{ ip: '192.168.2.3', subnet: '' }]);
});

test('does not reuse a stale IP after the agent reports no LAN', () => {
  assert.deepEqual(deviceLan({ ipAddress: '192.168.1.2', lanNetworks: [] }), { ipAddress: null, lanNetworks: [] });
});

test('normalizes older reports, excluding duplicates, virtual and invalid addresses', () => {
  const real = { ip: '10.0.2.5', subnet: '10.0.2.0/24' };
  const lanNetworks = [null, {ip:'bad'}, {ip:'127.0.0.1'}, {ip:'169.254.1.1'}, {ip:'::1'},
    {name:'vEthernet (WSL)',ip:'172.27.1.1'}, {...real, name:'Ethernet',gateway:'10.0.2.1'}, real];
  assert.deepEqual(deviceLan({ lanNetworks }), { ipAddress: real.ip, lanNetworks: [real] });
});
