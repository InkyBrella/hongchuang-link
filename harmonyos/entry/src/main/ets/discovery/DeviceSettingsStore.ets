import { common } from '@kit.AbilityKit';
import { preferences } from '@kit.ArkData';
import {
  activateDefaultPairingByDevice,
  loadPairingSummary,
  removeStoredPairingByDevice
} from '../pairing/PairingAsset';

export type AutoConnectMode = 'never' | 'defaultOnly' | 'allPaired';

export interface PairedComputerRecord {
  deviceId: string;
  deviceName: string;
  address: string;
  port: string;
  serverId: string;
  caDer: string;
  pin: string;
  isDefault: boolean;
  lastSeenMs: number;
}

interface StoredRecordsEnvelope {
  records: PairedComputerRecord[];
}

const preferenceName = 'lan-file-transfer-discovery';
const autoScanKey = 'auto-scan-enabled-v1';
const autoConnectKey = 'auto-connect-mode-v1';
const pairedComputersKey = 'paired-computers-json-v1';
const maxRecordsJsonLength = 60000;
const clientInstanceIdKey = 'local-client-instance-id-v1';
let cachedClientInstanceId: string = '';

function normalizeMode(mode: string): AutoConnectMode {
  return mode === 'never' || mode === 'allPaired' ? mode : 'defaultOnly';
}

function validRecord(record: PairedComputerRecord | null): boolean {
  return record !== null && typeof record.deviceId === 'string' && record.deviceId.length > 0 &&
    typeof record.deviceName === 'string' && typeof record.address === 'string' && typeof record.port === 'string' &&
    typeof record.serverId === 'string' && typeof record.caDer === 'string' && typeof record.pin === 'string' &&
    typeof record.isDefault === 'boolean' && typeof record.lastSeenMs === 'number';
}

async function openStore(context: common.Context): Promise<preferences.Preferences> {
  return await preferences.getPreferences(context, { name: preferenceName });
}

async function writeRecords(context: common.Context, records: PairedComputerRecord[]): Promise<void> {
  const store = await openStore(context);
  const envelope: StoredRecordsEnvelope = { records };
  await store.put(pairedComputersKey, JSON.stringify(envelope));
  await store.flush();
}

function parseRecords(raw: string): PairedComputerRecord[] {
  if (raw.length === 0 || raw.length > maxRecordsJsonLength) {
    return [];
  }
  let parsed: StoredRecordsEnvelope | null;
  try {
    parsed = JSON.parse(raw) as StoredRecordsEnvelope | null;
  } catch (_) {
    return [];
  }
  if (parsed === null || !Array.isArray(parsed.records)) {
    return [];
  }
  const records: PairedComputerRecord[] = [];
  for (let index = 0; index < parsed.records.length; index++) {
    const record = parsed.records[index];
    if (validRecord(record)) {
      records.push(record);
    }
  }
  return records;
}

export async function loadAutoScanEnabled(context: common.Context): Promise<boolean> {
  const store = await openStore(context);
  const value = await store.get(autoScanKey, true);
  if (typeof value === 'boolean') {
    return value;
  }
  return true;
}

export async function saveAutoScanEnabled(context: common.Context, enabled: boolean): Promise<void> {
  const store = await openStore(context);
  await store.put(autoScanKey, enabled);
  await store.flush();
}

export async function loadAutoConnectMode(context: common.Context): Promise<AutoConnectMode> {
  const store = await openStore(context);
  const value = await store.get(autoConnectKey, 'defaultOnly');
  if (typeof value === 'string') {
    return normalizeMode(value);
  }
  return 'defaultOnly';
}

export async function saveAutoConnectMode(context: common.Context, mode: AutoConnectMode): Promise<void> {
  const store = await openStore(context);
  await store.put(autoConnectKey, normalizeMode(mode));
  await store.flush();
}

function randomHex32(): string {
  const value = Math.floor(Math.random() * 0x100000000) >>> 0;
  return ('00000000' + value.toString(16)).slice(-8);
}

export async function loadOrCreateClientInstanceId(context: common.Context): Promise<string> {
  if (cachedClientInstanceId.length >= 12) {
    return cachedClientInstanceId;
  }
  const store = await openStore(context);
  const stored = await store.get(clientInstanceIdKey, '');
  if (typeof stored === 'string' && stored.length >= 12) {
    cachedClientInstanceId = stored;
    return cachedClientInstanceId;
  }
  const generated = 'hm-' + randomHex32() + randomHex32() + randomHex32();
  cachedClientInstanceId = generated;
  await store.put(clientInstanceIdKey, generated);
  await store.flush();
  return generated;
}

export function peekClientInstanceId(): string {
  return cachedClientInstanceId;
}

export function shortInstanceSuffix(instanceId: string): string {
  if (instanceId.length < 4) {
    return instanceId.toUpperCase();
  }
  return '#' + instanceId.slice(-4).toUpperCase();
}

export async function loadPairedComputerRecords(context: common.Context): Promise<PairedComputerRecord[]> {
  const store = await openStore(context);
  const raw = await store.get(pairedComputersKey, '');
  const records = typeof raw === 'string' ? parseRecords(raw) : [];
  const summary = await loadPairingSummary().catch(() => undefined);
  if (summary !== undefined) {
    let hasSummary = false;
    for (let index = 0; index < records.length; index++) {
      if (records[index].deviceId === summary.deviceId) {
        hasSummary = true;
        break;
      }
    }
    if (!hasSummary) {
      const retained: PairedComputerRecord[] = [];
      for (let index = 0; index < records.length; index++) {
        const record = records[index];
        if (record.address === summary.address && record.port === summary.port) {
          continue;
        }
        retained.push(withDefault(record, false));
      }
      const migrated: PairedComputerRecord = {
        deviceId: summary.deviceId,
        deviceName: 'Windows 电脑',
        address: summary.address,
        port: summary.port,
        serverId: '',
        caDer: summary.caDer,
        pin: summary.pin,
        isDefault: true,
        lastSeenMs: Date.now()
      };
      retained.push(migrated);
      await writeRecords(context, retained);
      return retained;
    }
  }
  return records;
}

export async function updatePairedComputerMeta(context: common.Context, deviceId: string, deviceName: string,
  serverId: string, lastSeenMs: number): Promise<void> {
  const records = await loadPairedComputerRecords(context);
  let changed = false;
  const next: PairedComputerRecord[] = [];
  for (let index = 0; index < records.length; index++) {
    const record = records[index];
    if (record.deviceId === deviceId) {
      const updated: PairedComputerRecord = {
        deviceId: record.deviceId,
        deviceName: deviceName.length > 0 ? deviceName : record.deviceName,
        address: record.address,
        port: record.port,
        serverId: serverId.length > 0 ? serverId : record.serverId,
        caDer: record.caDer,
        pin: record.pin,
        isDefault: record.isDefault,
        lastSeenMs
      };
      next.push(updated);
      changed = true;
    } else {
      next.push(record);
    }
  }
  if (changed) {
    await writeRecords(context, next);
  }
}

export async function upsertPairedComputerRecord(context: common.Context,
  record: PairedComputerRecord): Promise<void> {
  const records = await loadPairedComputerRecords(context);
  const next: PairedComputerRecord[] = [];
  let replaced = false;
  for (let index = 0; index < records.length; index++) {
    const existing = records[index];
    const sameDevice = existing.deviceId === record.deviceId;
    const sameServer = record.serverId.length > 0 && existing.serverId === record.serverId;
    const sameEndpoint = existing.address === record.address && existing.port === record.port;
    if (sameDevice || sameServer || sameEndpoint) {
      if (!replaced) {
        next.push(record);
        replaced = true;
      }
      if (existing.deviceId !== record.deviceId) {
        await removeStoredPairingByDevice(existing.deviceId).catch(() => {});
      }
    } else {
      next.push(record.isDefault ? withDefault(existing, false) : existing);
    }
  }
  if (!replaced) {
    if (record.isDefault) {
      for (let index = 0; index < next.length; index++) {
        next[index] = withDefault(next[index], false);
      }
    }
    next.push(record);
  }
  await writeRecords(context, next);
}

export async function setDefaultPairedComputer(context: common.Context, deviceId: string): Promise<boolean> {
  const records = await loadPairedComputerRecords(context);
  let found = false;
  const next: PairedComputerRecord[] = [];
  for (let index = 0; index < records.length; index++) {
    const record = records[index];
    const isTarget = record.deviceId === deviceId;
    if (isTarget) {
      found = true;
    }
    next.push(withDefault(record, isTarget));
  }
  if (!found) {
    return false;
  }
  await writeRecords(context, next);
  await activateDefaultPairingByDevice(deviceId);
  return true;
}

export async function removePairedComputerRecord(context: common.Context, deviceId: string): Promise<void> {
  const records = await loadPairedComputerRecords(context);
  const removedDefault = records.some((record: PairedComputerRecord) => record.deviceId === deviceId && record.isDefault);
  const next: PairedComputerRecord[] = [];
  for (let index = 0; index < records.length; index++) {
    const record = records[index];
    if (record.deviceId !== deviceId) {
      next.push(record);
    }
  }
  if (removedDefault && next.length > 0) {
    next[0] = withDefault(next[0], true);
    await activateDefaultPairingByDevice(next[0].deviceId);
  }
  await writeRecords(context, next);
  await removeStoredPairingByDevice(deviceId);
}

function withDefault(record: PairedComputerRecord, isDefault: boolean): PairedComputerRecord {
  return {
    deviceId: record.deviceId,
    deviceName: record.deviceName,
    address: record.address,
    port: record.port,
    serverId: record.serverId,
    caDer: record.caDer,
    pin: record.pin,
    isDefault,
    lastSeenMs: record.lastSeenMs
  };
}
