import { common } from '@kit.AbilityKit';
import { preferences } from '@kit.ArkData';
import { asset } from '@kit.AssetStoreKit';
import { util } from '@kit.ArkTS';
import { BusinessError } from '@kit.BasicServicesKit';
import { loadPairingSummary, SavedPairingSummary } from '../pairing/PairingAsset';

export type AutoConnectMode = 'never' | 'defaultOnly' | 'allPaired';

export interface NearbyComputerItem {
  instanceId: string;
  deviceName: string;
  address: string;
  port: number;
  isPaired: boolean;
}

export interface PairedComputerItem {
  deviceId: string;
  deviceName: string;
  endpoint: string;
  isDefault: boolean;
  isOnline: boolean;
  lastSeenText: string;
}

export interface OutgoingPairRequestState {
  active: boolean;
  targetName: string;
  targetEndpoint: string;
  verificationCode: string;
  statusText: string;
  isError: boolean;
}

export interface DiscoveryPreferences {
  autoScanEnabled: boolean;
  autoConnectMode: AutoConnectMode;
}

export interface ScanComputersResult {
  computers: NearbyComputerItem[];
  statusText: string;
  isError: boolean;
}

export interface DiscoveryActionResult {
  success: boolean;
  statusText: string;
  isError: boolean;
}

interface DiscoveryBackend {
  scanNearbyComputers(): Promise<NearbyComputerItem[]>;
  requestConnection(target: NearbyComputerItem): Promise<OutgoingPairRequestState>;
}

const discoveryBackend: DiscoveryBackend | undefined = undefined;

const preferenceName = 'lan-file-transfer-discovery';
const autoScanKey = 'auto-scan-enabled-v1';
const autoConnectKey = 'auto-connect-mode-v1';
const defaultComputerKey = 'default-computer-v1';
const pairingAliasText = 'lan-file-transfer-windows-pairing-v1';

const backendPendingText = '当前版本尚未接入局域网发现模块，暂时无法自动扫描或发起连接请求；请使用「扫码配对」连接电脑。';

function normalizeAutoConnectMode(value: string): AutoConnectMode {
  if (value === 'never' || value === 'allPaired' || value === 'defaultOnly') {
    return value;
  }
  return 'defaultOnly';
}

async function openStorage(context: common.Context): Promise<preferences.Preferences> {
  let storage: preferences.Preferences;
  try {
    storage = await preferences.getPreferences(context, { name: preferenceName });
  } catch (error) {
    throw new Error(`无法打开本地设置存储：${(error as BusinessError).message}`);
  }
  return storage;
}

export async function loadDiscoveryPreferences(context: common.Context): Promise<DiscoveryPreferences> {
  try {
    const storage = await openStorage(context);
    const scanValue = await storage.get(autoScanKey, true);
    const modeValue = await storage.get(autoConnectKey, 'defaultOnly');
    return {
      autoScanEnabled: typeof scanValue === 'boolean' ? scanValue : true,
      autoConnectMode: normalizeAutoConnectMode(typeof modeValue === 'string' ? modeValue : 'defaultOnly')
    };
  } catch (_) {
    return { autoScanEnabled: true, autoConnectMode: 'defaultOnly' };
  }
}

export async function saveDiscoveryPreferences(context: common.Context,
  prefs: DiscoveryPreferences): Promise<void> {
  const mode: AutoConnectMode = normalizeAutoConnectMode(prefs.autoConnectMode);
  const storage = await openStorage(context);
  try {
    await storage.put(autoScanKey, prefs.autoScanEnabled);
    await storage.put(autoConnectKey, mode);
    await storage.flush();
  } catch (error) {
    throw new Error(`无法保存设备发现设置：${(error as BusinessError).message}`);
  }
}

async function loadDefaultComputerId(context: common.Context | undefined): Promise<string> {
  if (context === undefined) {
    return '';
  }
  try {
    const storage = await openStorage(context);
    const value = await storage.get(defaultComputerKey, '');
    return typeof value === 'string' ? value : '';
  } catch (_) {
    return '';
  }
}

async function saveDefaultComputerId(context: common.Context, deviceId: string): Promise<void> {
  const storage = await openStorage(context);
  try {
    if (deviceId.length === 0) {
      await storage.delete(defaultComputerKey);
    } else {
      await storage.put(defaultComputerKey, deviceId);
    }
    await storage.flush();
  } catch (error) {
    throw new Error(`无法保存默认电脑：${(error as BusinessError).message}`);
  }
}

function pairingSummaryToItem(summary: SavedPairingSummary, defaultId: string): PairedComputerItem {
  const isDefault = defaultId.length === 0 || defaultId === summary.deviceId;
  return {
    deviceId: summary.deviceId,
    deviceName: 'Windows 电脑',
    endpoint: `${summary.address}:${summary.port}`,
    isDefault: isDefault,
    isOnline: false,
    lastSeenText: '已保存配对'
  };
}

export async function loadPairedComputers(context?: common.Context): Promise<PairedComputerItem[]> {
  let summary: SavedPairingSummary | undefined;
  try {
    summary = await loadPairingSummary();
  } catch (_) {
    return [];
  }
  if (summary === undefined) {
    return [];
  }
  const defaultId = await loadDefaultComputerId(context);
  return [pairingSummaryToItem(summary, defaultId)];
}

export async function scanNearbyComputers(): Promise<ScanComputersResult> {
  if (discoveryBackend === undefined) {
    return { computers: [], statusText: backendPendingText, isError: false };
  }
  try {
    const computers = await discoveryBackend.scanNearbyComputers();
    return {
      computers: computers,
      statusText: computers.length === 0 ? '附近暂未发现可连接的电脑。' : '',
      isError: false
    };
  } catch (_) {
    return { computers: [], statusText: '扫描附近电脑时出现异常，请稍后重试。', isError: true };
  }
}

export async function requestConnection(target: NearbyComputerItem): Promise<OutgoingPairRequestState> {
  if (discoveryBackend === undefined) {
    return {
      active: false,
      targetName: target.deviceName,
      targetEndpoint: `${target.address}:${target.port}`,
      verificationCode: '',
      statusText: backendPendingText,
      isError: true
    };
  }
  try {
    return await discoveryBackend.requestConnection(target);
  } catch (_) {
    return {
      active: false,
      targetName: target.deviceName,
      targetEndpoint: `${target.address}:${target.port}`,
      verificationCode: '',
      statusText: '发起连接请求时出现异常，请稍后重试。',
      isError: true
    };
  }
}

export function cancelOutgoingRequest(state: OutgoingPairRequestState): OutgoingPairRequestState {
  return {
    active: false,
    targetName: state.targetName,
    targetEndpoint: state.targetEndpoint,
    verificationCode: '',
    statusText: '已取消等待电脑端确认。',
    isError: false
  };
}

export async function setDefaultComputer(context: common.Context,
  deviceId: string): Promise<DiscoveryActionResult> {
  if (deviceId.length === 0) {
    return { success: false, statusText: '未找到要设为默认的电脑。', isError: true };
  }
  try {
    await saveDefaultComputerId(context, deviceId);
    return { success: true, statusText: '已将这台电脑设为默认电脑。', isError: false };
  } catch (_) {
    return { success: false, statusText: '保存默认电脑失败，请稍后重试。', isError: true };
  }
}

export async function removePairedComputer(context: common.Context,
  deviceId: string): Promise<DiscoveryActionResult> {
  if (deviceId.length === 0) {
    return { success: false, statusText: '未找到要删除的配对电脑。', isError: true };
  }
  let summary: SavedPairingSummary | undefined;
  try {
    summary = await loadPairingSummary();
  } catch (_) {
    return { success: false, statusText: '读取本机配对凭证失败，请稍后重试。', isError: true };
  }
  if (summary === undefined) {
    return { success: true, statusText: '本机未找到该电脑的配对凭证，已视为删除完成。', isError: false };
  }
  if (summary.deviceId !== deviceId) {
    return { success: false, statusText: '本机保存的配对凭证与所选电脑不一致，未执行删除。', isError: true };
  }
  try {
    const query: asset.AssetMap = new Map<asset.Tag, asset.Value>();
    query.set(asset.Tag.ALIAS, new util.TextEncoder().encodeInto(pairingAliasText));
    await asset.remove(query);
    await saveDefaultComputerId(context, '');
    return { success: true, statusText: '已删除配对并清除本机保存的凭证。', isError: false };
  } catch (error) {
    if ((error as BusinessError).code === asset.ErrorCode.NOT_FOUND) {
      await saveDefaultComputerId(context, '');
      return { success: true, statusText: '本机未找到该电脑的配对凭证，已视为删除完成。', isError: false };
    }
    return { success: false, statusText: '删除配对时出现异常，请稍后重试。', isError: true };
  }
}
