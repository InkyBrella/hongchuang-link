import { BusinessError } from '@kit.BasicServicesKit';
import { http } from '@kit.NetworkKit';
import { PairingInvitation } from './PairingCode';
import { StoredPairing } from './PairingAsset';

interface PairingRequest {
  token: string;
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

export async function redeemPairing(invitation: PairingInvitation): Promise<http.HttpResponse> {
  const options = lanRequestOptions(http.RequestMethod.POST);
  const body: PairingRequest = { token: invitation.token };
  options.header = { 'Content-Type': 'application/json' };
  options.extraData = JSON.stringify(body);
  applyHttpsTrust(options, invitation.caDer, invitation.pin);
  const request = http.createHttp();
  try {
    return await request.request(`https://${invitation.address}:${invitation.port}/v1/pair`, options);
  } catch (error) {
    throw new Error(windowsConnectionMessage((error as BusinessError).code, true));
  } finally {
    request.destroy();
  }
}

export async function pairedTransferRequest(pairing: StoredPairing, method: http.RequestMethod, path: string,
  data?: string | ArrayBuffer, readTimeout: number = 15000, binaryLimit: number = 0): Promise<http.HttpResponse> {
  const options = lanRequestOptions(method);
  options.readTimeout = readTimeout;
  if (binaryLimit > 0) {
    options.expectDataType = http.HttpDataType.ARRAY_BUFFER;
    options.maxLimit = binaryLimit;
  }
  if (data === undefined) {
    options.header = { 'Authorization': `Bearer ${pairing.credential}` };
  } else {
    options.header = { 'Authorization': `Bearer ${pairing.credential}`,
      'Content-Type': typeof data === 'string' ? 'application/json' : 'application/octet-stream' };
    options.extraData = data;
  }
  applyHttpsTrust(options, pairing.caDer, pairing.pin);
  const request = http.createHttp();
  try {
    return await request.request(`https://${pairing.address}:${pairing.port}${path}`, options);
  } catch (error) {
    throw new Error(windowsConnectionMessage((error as BusinessError).code, true));
  } finally {
    request.destroy();
  }
}
