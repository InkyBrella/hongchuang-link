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

const assetAlias = new util.TextEncoder().encodeInto('lan-file-transfer-windows-pairing-v1');
const maxAssetSecretBytes = 1024;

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
    const attributes: asset.AssetMap = new Map<asset.Tag, asset.Value>();
    attributes.set(asset.Tag.ALIAS, assetAlias);
    attributes.set(asset.Tag.SECRET, secret);
    attributes.set(asset.Tag.ACCESSIBILITY, asset.Accessibility.DEVICE_UNLOCKED);
    attributes.set(asset.Tag.SYNC_TYPE, asset.SyncType.NEVER);
    attributes.set(asset.Tag.CONFLICT_RESOLUTION, asset.ConflictResolution.OVERWRITE);
    await asset.add(attributes);
  } catch (_) {
    throw new Error('Could not save pairing asset');
  } finally {
    secret.fill(0);
  }
}

export async function loadStoredPairing(): Promise<StoredPairing | undefined> {
  const query: asset.AssetMap = new Map<asset.Tag, asset.Value>();
  query.set(asset.Tag.ALIAS, assetAlias);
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

export async function loadPairingSummary(): Promise<SavedPairingSummary | undefined> {
  const record = await loadStoredPairing();
  if (record === undefined) {
    return undefined;
  }
  return { address: record.address, port: record.port, caDer: record.caDer, pin: record.pin, deviceId: record.deviceId };
}
