import { socket } from '@kit.NetworkKit';
import { util } from '@kit.ArkTS';
import { fetchDiscoverInfo } from './PairRequestClient';

export const discoveryPort = 45876;

export interface DiscoveredComputerInfo {
  address: string;
  deviceName: string;
  platform: string;
  httpsPort: number;
  instanceId: string;
  serverId: string;
  caDer: string;
  spkiSha256: string;
  isPaired: boolean;
  lastSeenMs: number;
}

interface DiscoveryBeacon {
  type: string;
  version: number;
  instanceId: string;
  deviceName: string;
  platform: string;
  httpsPort: number;
}

interface ProbeFrame {
  type: string;
  version: number;
}

const collectWindowMs = 1100;

function parseBeacon(text: string): DiscoveryBeacon | undefined {
  if (text.length === 0 || text.length > 2048) {
    return undefined;
  }
  let beacon: DiscoveryBeacon | null;
  try {
    beacon = JSON.parse(text) as DiscoveryBeacon | null;
  } catch (_) {
    return undefined;
  }
  if (beacon === null || beacon.type !== 'hcl_beacon' || beacon.version !== 1 ||
    typeof beacon.instanceId !== 'string' || beacon.instanceId.length === 0 ||
    typeof beacon.deviceName !== 'string' || typeof beacon.platform !== 'string' ||
    typeof beacon.httpsPort !== 'number' || beacon.httpsPort < 1 || beacon.httpsPort > 65535) {
    return undefined;
  }
  return beacon;
}

async function bindSocket(instance: socket.UDPSocket): Promise<void> {
  try {
    await instance.bind({ address: '0.0.0.0', port: discoveryPort, family: 1 });
  } catch (_) {
    await instance.bind({ address: '0.0.0.0', port: 0, family: 1 });
  }
}

export async function discoverNearbyComputers(knownIps: string[],
  pairedServerIds: string[]): Promise<DiscoveredComputerInfo[]> {
  const udp = socket.constructUDPSocketInstance();
  const found = new Map<string, DiscoveryBeacon>();
  const foundAddress = new Map<string, string>();
  let closed = false;

  try {
    await bindSocket(udp);
    await udp.setExtraOptions({ broadcast: true, reuseAddress: true });
    udp.on('message', (info: socket.SocketMessageInfo) => {
      if (closed) {
        return;
      }
      const text = new util.TextDecoder('utf-8').decodeToString(new Uint8Array(info.message));
      const beacon = parseBeacon(text);
      if (beacon === undefined) {
        return;
      }
      const address = info.remoteInfo.address;
      found.set(beacon.instanceId, beacon);
      foundAddress.set(beacon.instanceId, address);
    });

    const probe: ProbeFrame = { type: 'hcl_probe', version: 1 };
    const probeText = JSON.stringify(probe);
    try {
      await udp.send({ data: probeText, address: { address: '255.255.255.255', port: discoveryPort, family: 1 } });
    } catch (_) {
    }
    for (let index = 0; index < knownIps.length; index++) {
      const ip = knownIps[index];
      if (ip.length === 0) {
        continue;
      }
      try {
        await udp.send({ data: probeText, address: { address: ip, port: discoveryPort, family: 1 } });
      } catch (_) {
      }
    }

    await new Promise<void>((resolve) => {
      setTimeout(() => resolve(), collectWindowMs);
    });
  } finally {
    closed = true;
    try {
      await udp.close();
    } catch (_) {
    }
  }

  const pairedSet: Set<string> = new Set<string>();
  for (let index = 0; index < pairedServerIds.length; index++) {
    pairedSet.add(pairedServerIds[index]);
  }
  const entries: DiscoveryBeacon[] = [];
  found.forEach((beacon: DiscoveryBeacon, _instanceId: string) => {
    entries.push(beacon);
  });
  const now = Date.now();
  const tasks: Promise<DiscoveredComputerInfo | undefined>[] = [];
  for (let index = 0; index < entries.length; index++) {
    const beacon = entries[index];
    const address = foundAddress.get(beacon.instanceId) ?? '';
    tasks.push(enrichBeacon(beacon, address, pairedSet, now));
  }
  const resolved = await Promise.all(tasks);
  const infos: DiscoveredComputerInfo[] = [];
  for (let index = 0; index < resolved.length; index++) {
    const info = resolved[index];
    if (info !== undefined) {
      infos.push(info);
    }
  }
  return infos;
}

async function enrichBeacon(beacon: DiscoveryBeacon, address: string, pairedSet: Set<string>,
  now: number): Promise<DiscoveredComputerInfo | undefined> {
  try {
    const detail = await fetchDiscoverInfo(address, beacon.httpsPort);
    const discovered: DiscoveredComputerInfo = {
      address,
      deviceName: beacon.deviceName,
      platform: beacon.platform,
      httpsPort: beacon.httpsPort,
      instanceId: beacon.instanceId,
      serverId: detail.serverId,
      caDer: detail.caDer,
      spkiSha256: detail.spkiSha256,
      isPaired: pairedSet.has(detail.serverId) || pairedSet.has(beacon.instanceId),
      lastSeenMs: now
    };
    return discovered;
  } catch (_) {
    return undefined;
  }
}
