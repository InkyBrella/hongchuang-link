import { common } from '@kit.AbilityKit';
import { deviceInfo } from '@kit.BasicServicesKit';
import { util } from '@kit.ArkTS';
import { rcp } from '@kit.RemoteCommunicationKit';
import { savePairingForDevice } from '../pairing/PairingAsset';
import { PairingCredential, PairingPreview } from '../pairing/PairingCode';
import {
  PairedComputerRecord,
  peekClientInstanceId,
  shortInstanceSuffix,
  upsertPairedComputerRecord
} from './DeviceSettingsStore';

export interface DiscoverHostInfo {
  address: string;
  version: number;
  serverId: string;
  deviceName: string;
  platform: string;
  httpsPort: number;
  caDer: string;
  spkiSha256: string;
}

export interface PairRequestTicket {
  requestId: string;
  status: string;
  verificationCode: string;
  expiresInSeconds: number;
}

export interface PairRequestPollResult {
  requestId: string;
  status: string;
  deviceId: string;
  serverId: string;
  serverName: string;
}

interface HttpTextResponse {
  statusCode: number;
  body: string;
}

interface CaptureSink {
  size: number;
  exceeded: boolean;
  buffer: Uint8Array;
}

interface DiscoverPayload {
  version: number;
  serverId: string;
  deviceName: string;
  platform: string;
  httpsPort: number;
  caDer: string;
  spkiSha256: string;
}

interface PairRequestBody {
  clientName: string;
  platform: string;
  clientInstanceId: string;
}

interface PairRequestTicketPayload {
  requestId: string;
  status: string;
  verificationCode: string;
  expiresInSeconds: number;
}

interface PairRequestStatusPayload {
  requestId: string;
  status: string;
  verificationCode: string;
  deviceId: string | null;
  credential: string | null;
  serverId: string;
  serverName: string;
}

function derToPem(caDer: string): string {
  const normalized = caDer.replace(/\s/g, '');
  const lines = normalized.match(/.{1,64}/g) ?? [];
  return '-----BEGIN CERTIFICATE-----\n' + lines.join('\n') + '\n-----END CERTIFICATE-----\n';
}

async function performRequest(url: string, method: rcp.HttpMethod, headers: rcp.RequestHeaders,
  data: string | undefined, caPem: string, pin: string, trusted: boolean): Promise<HttpTextResponse> {
  const sink: CaptureSink = { size: 0, exceeded: false, buffer: new Uint8Array(16384) };
  let session: rcp.Session | undefined;
  try {
    if (trusted) {
      session = rcp.createSession({
        requestConfiguration: {
          proxy: 'no-proxy',
          transfer: { autoRedirect: false, timeout: { connectMs: 3000, transferMs: 5000 } },
          security: {
            remoteValidation: { content: caPem },
            certificatePinning: { kind: 'public-key', publicKeyHash: pin, hashAlgorithm: 'SHA-256' }
          },
          tracing: {
            httpEventsHandler: {
              onDataReceive: (chunk: ArrayBuffer): number => {
                if (sink.exceeded || chunk.byteLength > sink.buffer.byteLength - sink.size) {
                  sink.exceeded = true;
                  session?.cancel();
                  return 0;
                }
                sink.buffer.set(new Uint8Array(chunk), sink.size);
                sink.size += chunk.byteLength;
                return chunk.byteLength;
              }
            }
          }
        }
      });
    } else {
      session = rcp.createSession({
        requestConfiguration: {
          proxy: 'no-proxy',
          transfer: { autoRedirect: false, timeout: { connectMs: 3000, transferMs: 4000 } },
          security: { remoteValidation: 'skip' },
          tracing: {
            httpEventsHandler: {
              onDataReceive: (chunk: ArrayBuffer): number => {
                if (sink.exceeded || chunk.byteLength > sink.buffer.byteLength - sink.size) {
                  sink.exceeded = true;
                  session?.cancel();
                  return 0;
                }
                sink.buffer.set(new Uint8Array(chunk), sink.size);
                sink.size += chunk.byteLength;
                return chunk.byteLength;
              }
            }
          }
        }
      });
    }
    const request = new rcp.Request(url, method, headers, data);
    const response = await session.fetch(request);
    if (sink.exceeded) {
      throw new Error('响应超出大小限制。');
    }
    const result: HttpTextResponse = {
      statusCode: response.statusCode,
      body: util.TextDecoder.create('utf-8').decodeToString(sink.buffer.subarray(0, sink.size))
    };
    return result;
  } finally {
    session?.close();
  }
}

export function localPhoneDisplayName(clientInstanceId?: string): string {
  const base = (deviceInfo.marketName || deviceInfo.productModel || '').trim() || 'HarmonyOS 手机';
  const id = (clientInstanceId !== undefined && clientInstanceId.length > 0) ? clientInstanceId : peekClientInstanceId();
  if (id.length >= 4) {
    return base + ' · ' + shortInstanceSuffix(id);
  }
  return base;
}

export async function fetchDiscoverInfo(address: string, port: number): Promise<DiscoverHostInfo> {
  const url = 'https://' + address + ':' + String(port) + '/v1/discover/info';
  const headers: rcp.RequestHeaders = {};
  const response = await performRequest(url, 'GET', headers, undefined, '', '', false);
  if (response.statusCode !== 200) {
    throw new Error('电脑未返回发现信息。');
  }
  const payload = JSON.parse(response.body) as DiscoverPayload | null;
  if (payload === null || typeof payload.serverId !== 'string' || typeof payload.caDer !== 'string' ||
    typeof payload.spkiSha256 !== 'string' || !Number.isSafeInteger(payload.httpsPort) ||
    payload.httpsPort < 1 || payload.httpsPort > 65535) {
    throw new Error('电脑返回的发现信息无效。');
  }
  const hostInfo: DiscoverHostInfo = {
    address,
    version: payload.version,
    serverId: payload.serverId,
    deviceName: typeof payload.deviceName === 'string' ? payload.deviceName : 'Windows 电脑',
    platform: typeof payload.platform === 'string' ? payload.platform : 'windows',
    httpsPort: payload.httpsPort,
    caDer: payload.caDer,
    spkiSha256: payload.spkiSha256
  };
  return hostInfo;
}

export async function submitPairRequest(info: DiscoverHostInfo, clientName: string,
  clientInstanceId: string = ''): Promise<PairRequestTicket> {
  const caPem = derToPem(info.caDer);
  const url = 'https://' + info.address + ':' + String(info.httpsPort) + '/v1/pair/requests';
  const headers: rcp.RequestHeaders = { 'Content-Type': 'application/json' };
  const id = clientInstanceId.length > 0 ? clientInstanceId : peekClientInstanceId();
  let resolvedName = clientName.length === 0 || clientName === 'HarmonyOS 手机' ?
    localPhoneDisplayName(id) : clientName;
  if (resolvedName !== localPhoneDisplayName(id) && id.length >= 4) {
    resolvedName = resolvedName + ' · ' + shortInstanceSuffix(id);
  }
  const body: PairRequestBody = { clientName: resolvedName, platform: 'harmonyos', clientInstanceId: id };
  const response = await performRequest(url, 'POST', headers, JSON.stringify(body), caPem, info.spkiSha256, true);
  if (response.statusCode !== 201) {
    throw new Error('电脑拒绝了配对请求。');
  }
  const payload = JSON.parse(response.body) as PairRequestTicketPayload | null;
  if (payload === null || typeof payload.requestId !== 'string' || typeof payload.status !== 'string' ||
    typeof payload.verificationCode !== 'string') {
    throw new Error('电脑返回的配对请求无效。');
  }
  const ticket: PairRequestTicket = {
    requestId: payload.requestId,
    status: payload.status,
    verificationCode: payload.verificationCode,
    expiresInSeconds: typeof payload.expiresInSeconds === 'number' ? payload.expiresInSeconds : 120
  };
  return ticket;
}

export async function pollPairRequestOnce(context: common.Context, info: DiscoverHostInfo,
  requestId: string): Promise<PairRequestPollResult> {
  const caPem = derToPem(info.caDer);
  const url = 'https://' + info.address + ':' + String(info.httpsPort) + '/v1/pair/requests/' + requestId;
  const headers: rcp.RequestHeaders = {};
  const response = await performRequest(url, 'GET', headers, undefined, caPem, info.spkiSha256, true);
  if (response.statusCode !== 200) {
    throw new Error('电脑未返回配对状态。');
  }
  const payload = JSON.parse(response.body) as PairRequestStatusPayload | null;
  if (payload === null || typeof payload.status !== 'string') {
    throw new Error('电脑返回的配对状态无效。');
  }
  const deviceId = typeof payload.deviceId === 'string' ? payload.deviceId : '';
  const credential = typeof payload.credential === 'string' ? payload.credential : '';
  if (payload.status === 'approved' && deviceId.length > 0 && credential.length > 0) {
    const preview: PairingPreview = {
      address: info.address,
      port: String(info.httpsPort),
      caDer: info.caDer,
      pin: info.spkiSha256
    };
    const credentialPair: PairingCredential = { deviceId, credential };
    await savePairingForDevice(preview, credentialPair, true);
    const record: PairedComputerRecord = {
      deviceId,
      deviceName: info.deviceName,
      address: info.address,
      port: String(info.httpsPort),
      serverId: info.serverId,
      caDer: info.caDer,
      pin: info.spkiSha256,
      isDefault: true,
      lastSeenMs: Date.now()
    };
    await upsertPairedComputerRecord(context, record);
  }
  const result: PairRequestPollResult = {
    requestId: typeof payload.requestId === 'string' ? payload.requestId : requestId,
    status: payload.status,
    deviceId,
    serverId: typeof payload.serverId === 'string' ? payload.serverId : info.serverId,
    serverName: typeof payload.serverName === 'string' ? payload.serverName : info.deviceName
  };
  return result;
}
