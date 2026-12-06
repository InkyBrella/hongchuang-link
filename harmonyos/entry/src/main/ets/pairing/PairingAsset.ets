import { util } from '@kit.ArkTS';
import { asset } from '@kit.AssetStoreKit';
import { BusinessError } from '@kit.BasicServicesKit';
import { isWindowsEndpoint, PairingCredential, PairingPreview, parsePairingCredential } from './PairingCode';

export interface StoredPairing extends PairingPreview {
  deviceId: string;
  credential: string;
}

export interface SavedPairingSummary extends PairingPreview {
  deviceId: string;
}

const defaultAliasText = 'lan-file-transfer-windows-pairing-v1';
const deviceAliasPrefix = 'lan-file-transfer-win-dev-';
const assetAlias = new util.TextEncoder().encodeInto(defaultAliasText);
const maxAssetSecretBytes = 1024;

function encodeAlias(aliasText: string): Uint8Array {
  return new util.TextEncoder().encodeInto(aliasText);
}

function deviceAliasText(deviceId: string): string {
  return deviceAliasPrefix + deviceId;
}

function encodePairing(target: PairingPreview, device: PairingCredential): Uint8Array {
  const record: StoredPairing = {
    address: target.address,
    port: target.port,
    caDer: target.caDer,
    pin: target.pin,
    deviceId: device.deviceId,
    credential: device.credential
  };
  return new util.TextEncoder().encodeInto(JSON.stringify(record));
}

async function writePairingAsset(alias: Uint8Array, secret: Uint8Array): Promise<void> {
  try {
    if (secret.length > maxAssetSecretBytes) {
      throw new Error('Pairing exceeds the asset size limit');
    }
    const attributes: asset.AssetMap = new Map<asset.Tag, asset.Value>();
    attributes.set(asset.Tag.ALIAS, alias);
    attributes.set(asset.Tag.SECRET, secret);
    attributes.set(asset.Tag.ACCESSIBILITY, asset.Accessibility.DEVICE_UNLOCKED);
    attributes.set(asset.Tag.SYNC_TYPE, asset.SyncType.NEVER);
    attributes.set(asset.Tag.CONFLICT_RESOLUTION, asset.ConflictResolution.OVERWRITE);
    await asset.add(attributes);
  } catch (_) {
    throw new Error('Could not save pairing asset');
  }
}

async function readPairingAsset(alias: Uint8Array): Promise<StoredPairing | undefined> {
  const query: asset.AssetMap = new Map<asset.Tag, asset.Value>();
  query.set(asset.Tag.ALIAS, alias);
  query.set(asset.Tag.RETURN_TYPE, asset.ReturnType.ALL);
  let results: asset.AssetMap[];
  try {
    results = await asset.query(query);
  } catch (error) {
    if ((error as BusinessError).code === asset.ErrorCode.NOT_FOUND) {
      return undefined;
    }
    throw new Error('Could not read pairing asset');
  }
  const secret = results[0]?.get(asset.Tag.SECRET);
  if (!(secret instanceof Uint8Array)) {
    throw new Error('Invalid pairing asset');
  }
  try {
    const text = new util.TextDecoder('utf-8').decodeToString(secret);
    const device = parsePairingCredential(text);
    const record = JSON.parse(text) as StoredPairing;
    if (device === undefined || typeof record.address !== 'string' || typeof record.port !== 'string' ||
      !isWindowsEndpoint(record.address, record.port) || typeof record.caDer !== 'string' ||
      typeof record.pin !== 'string') {
      throw new Error('Invalid pairing asset');
    }
    return { address: record.address, port: record.port, caDer: record.caDer, pin: record.pin,
      deviceId: device.deviceId, credential: device.credential };
  } finally {
    secret.fill(0);
  }
}

async function removePairingAsset(alias: Uint8Array): Promise<void> {
  const query: asset.AssetMap = new Map<asset.Tag, asset.Value>();
  query.set(asset.Tag.ALIAS, alias);
  try {
    await asset.remove(query);
  } catch (error) {
    if ((error as BusinessError).code === asset.ErrorCode.NOT_FOUND) {
      return;
    }
    throw new Error('Could not remove pairing asset');
  }
}

export function canSavePairing(target: PairingPreview): boolean {
  const sizeSample: PairingCredential = { deviceId: 'A'.repeat(22), credential: 'A'.repeat(43) };
  return encodePairing(target, sizeSample).length <= maxAssetSecretBytes;
}

export async function savePairing(target: PairingPreview, device: PairingCredential): Promise<void> {
  const secret = encodePairing(target, device);
  try {
    if (secret.length > maxAssetSecretBytes) {
      throw new Error('Pairing exceeds the asset size limit');
    }
    await writePairingAsset(assetAlias, secret);
    await writePairingAsset(encodeAlias(deviceAliasText(device.deviceId)), secret);
  } finally {
    secret.fill(0);
  }
}

export async function savePairingForDevice(target: PairingPreview, device: PairingCredential,
  setAsDefault: boolean = true): Promise<void> {
  const secret = encodePairing(target, device);
  try {
    if (secret.length > maxAssetSecretBytes) {
      throw new Error('Pairing exceeds the asset size limit');
    }
    await writePairingAsset(encodeAlias(deviceAliasText(device.deviceId)), secret);
    if (setAsDefault) {
      await writePairingAsset(assetAlias, secret);
    }
  } finally {
    secret.fill(0);
  }
}

export async function loadStoredPairing(): Promise<StoredPairing | undefined> {
  return await readPairingAsset(assetAlias);
}

export async function loadStoredPairingByDevice(deviceId: string): Promise<StoredPairing | undefined> {
  const stored = await readPairingAsset(encodeAlias(deviceAliasText(deviceId)));
  if (stored !== undefined) {
    return stored;
  }
  const fallback = await readPairingAsset(assetAlias);
  return fallback !== undefined && fallback.deviceId === deviceId ? fallback : undefined;
}

export async function activateDefaultPairingByDevice(deviceId: string): Promise<boolean> {
  const stored = await loadStoredPairingByDevice(deviceId);
  if (stored === undefined) {
    return false;
  }
  const credential: PairingCredential = { deviceId: stored.deviceId, credential: stored.credential };
  const secret = encodePairing(stored, credential);
  try {
    await writePairingAsset(assetAlias, secret);
    return true;
  } finally {
    secret.fill(0);
  }
}

export async function removeStoredPairingByDevice(deviceId: string): Promise<void> {
  await removePairingAsset(encodeAlias(deviceAliasText(deviceId)));
  const current = await readPairingAsset(assetAlias);
  if (current !== undefined && current.deviceId === deviceId) {
    await removePairingAsset(assetAlias);
  }
}

export async function loadPairingSummary(): Promise<SavedPairingSummary | undefined> {
  const record = await loadStoredPairing();
  if (record === undefined) {
    return undefined;
  }
  return { address: record.address, port: record.port, caDer: record.caDer, pin: record.pin, deviceId: record.deviceId };
}
