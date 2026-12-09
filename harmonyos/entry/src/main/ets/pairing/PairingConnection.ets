import { util } from '@kit.ArkTS';
import { BusinessError } from '@kit.BasicServicesKit';
import { http } from '@kit.NetworkKit';
import { rcp } from '@kit.RemoteCommunicationKit';
import { PairingInvitation, PairingPreview } from './PairingCode';
import { StoredPairing } from './PairingAsset';

interface PairingRequest {
  token: string;
  clientName?: string;
  clientInstanceId?: string;
}

export interface PairedResponse {
  responseCode: number;
  result: string | ArrayBuffer;
}

export function windowsConnectionMessage(code: number, https: boolean): string {
  switch (code) {
    case 2300007:
      return '无法连接 Windows。请检查服务是否启动，以及地址、端口和网络。';
    case 2300028:
      return '连接超时。请检查两端 Wi-Fi、Windows 防火墙和热点隔离。';
    case 2300047:
      return 'Windows 返回了重定向。请核对直接连接的地址和端口。';
    case 2300058:
    case 2300059:
    case 2300060:
    case 2300077:
      return 'HTTPS 身份校验失败。请核对 Windows 地址、CA 和公钥 PIN，或重新配对。';
    default:
      return https ? 'HTTPS 请求中断。请检查 Windows 服务、网络和配对信息。'
        : '请求中断。请检查 Windows 服务、地址和网络。';
  }
}

export function lanRequestOptions(method: http.RequestMethod): http.HttpRequestOptions {
  return {
    method: method,
    expectDataType: http.HttpDataType.STRING,
    usingCache: false,
    usingProxy: false,
    connectTimeout: 4000,
    readTimeout: 4000,
    maxLimit: 1024,
    maxRedirects: 0
  };
}

export function applyHttpsTrust(options: http.HttpRequestOptions, ca: string, pin: string): void {
  const lines = ca.match(/.{1,64}/g) ?? [];
  options.caData = `-----BEGIN CERTIFICATE-----\n${lines.join('\n')}\n-----END CERTIFICATE-----\n`;
  options.certificatePinning = { publicKeyHash: pin, hashAlgorithm: 'SHA-256' };
}

export async function redeemPairing(invitation: PairingInvitation, clientInstanceId?: string,
  clientName?: string): Promise<PairedResponse> {
  const body: PairingRequest = { token: invitation.token };
  if (clientInstanceId !== undefined && clientInstanceId.length > 0) {
    body.clientInstanceId = clientInstanceId;
  }
  if (clientName !== undefined && clientName.length > 0) {
    body.clientName = clientName;
  }
  return await secureRequest(invitation, 'POST', '/v1/pair', { 'Content-Type': 'application/json' },
    JSON.stringify(body), 4000, 0);
}

export async function pairedTransferRequest(pairing: StoredPairing, method: http.RequestMethod, path: string,
  data?: string | ArrayBuffer, readTimeout: number = 15000, binaryLimit: number = 0): Promise<PairedResponse> {
  const headers: rcp.RequestHeaders = { 'Authorization': `Bearer ${pairing.credential}` };
  if (data !== undefined) {
    headers['Content-Type'] = typeof data === 'string' ? 'application/json' : 'application/octet-stream';
  }
  return await secureRequest(pairing, method, path, headers, data, readTimeout, binaryLimit);
}

async function secureRequest(pairing: PairingPreview, method: rcp.HttpMethod, path: string,
  headers: rcp.RequestHeaders, data: string | ArrayBuffer | undefined, timeout: number,
  binaryLimit: number): Promise<PairedResponse> {
  const lines = pairing.caDer.match(/.{1,64}/g) ?? [];
  const caPem = `-----BEGIN CERTIFICATE-----\n${lines.join('\n')}\n-----END CERTIFICATE-----\n`;
  const buffer = new Uint8Array(binaryLimit > 0 ? binaryLimit : 1024);
  let size = 0;
  let limitExceeded = false;
  let session: rcp.Session | undefined;
  try {
    // Each request gets its own trust context, even after re-pairing at the same address.
    session = rcp.createSession({
      requestConfiguration: {
        proxy: 'no-proxy',
        transfer: { autoRedirect: false, timeout: { connectMs: 4000, transferMs: timeout } },
        security: {
          remoteValidation: { content: caPem },
          certificatePinning: { kind: 'public-key', publicKeyHash: pairing.pin, hashAlgorithm: 'SHA-256' }
        },
        tracing: {
          httpEventsHandler: {
            onDataReceive: (chunk: ArrayBuffer): number => {
              if (limitExceeded || chunk.byteLength > buffer.byteLength - size) {
                limitExceeded = true;
                session?.cancel();
                return 0;
              }
              buffer.set(new Uint8Array(chunk), size);
              size += chunk.byteLength;
              return chunk.byteLength;
            }
          }
        }
      }
    });
    const request = new rcp.Request(`https://${pairing.address}:${pairing.port}${path}`, method, headers, data);
    const response = await session.fetch(request);
    if (limitExceeded) {
      throw new Error('Response limit exceeded');
    }
    return {
      responseCode: response.statusCode,
      result: binaryLimit > 0 ? buffer.buffer.slice(0, size) :
        util.TextDecoder.create('utf-8').decodeToString(buffer.subarray(0, size))
    };
  } catch (error) {
    if (limitExceeded) {
      throw new Error('Windows 返回的响应超出大小限制。');
    }
    const code = (error as BusinessError).code;
    if (code === 1007900035 || code === 1007900090) {
      throw new Error(windowsConnectionMessage(2300060, true));
    }
    throw new Error(windowsConnectionMessage(code >= 1007900000 && code < 1007900100 ?
      2300000 + (code - 1007900000) : 0, true));
  } finally {
    session?.close();
  }
}
