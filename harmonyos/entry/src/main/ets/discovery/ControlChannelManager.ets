import { common } from '@kit.AbilityKit';
import { fileIo } from '@kit.CoreFileKit';
import { webSocket } from '@kit.NetworkKit';
import { loadStoredPairingByDevice } from '../pairing/PairingAsset';
import {
  AutoConnectMode,
  loadAutoConnectMode,
  loadPairedComputerRecords,
  PairedComputerRecord,
  removePairedComputerRecord
} from './DeviceSettingsStore';

interface ControlAuthHeader {
  Authorization: string;
}

interface ControlInboundFrame {
  type: string;
  deviceId?: string;
}

interface ControlPingFrame {
  type: string;
  ts: number;
}

type OnlineListener = (deviceId: string, online: boolean) => void;
type RevokedListener = (deviceId: string) => void;

const pingIntervalMs = 20000;

class ControlConnection {
  readonly deviceId: string;
  readonly socket: webSocket.WebSocket;
  pingTimer: number = -1;
  closed: boolean = false;

  constructor(deviceId: string, socket: webSocket.WebSocket) {
    this.deviceId = deviceId;
    this.socket = socket;
  }
}

export class ControlChannelManager {
  private static instance: ControlChannelManager | undefined = undefined;
  private readonly connections: Map<string, ControlConnection> = new Map<string, ControlConnection>();
  private readonly online: Map<string, boolean> = new Map<string, boolean>();
  private readonly onlineListeners: OnlineListener[] = [];
  private readonly revokedListeners: RevokedListener[] = [];
  private context: common.Context | undefined = undefined;

  static shared(): ControlChannelManager {
    if (ControlChannelManager.instance === undefined) {
      ControlChannelManager.instance = new ControlChannelManager();
    }
    return ControlChannelManager.instance;
  }

  isComputerOnline(deviceId: string): boolean {
    return this.online.get(deviceId) === true;
  }

  onOnlineChanged(listener: OnlineListener): void {
    this.onlineListeners.push(listener);
  }

  onRevoked(listener: RevokedListener): void {
    this.revokedListeners.push(listener);
  }

  private notifyOnline(deviceId: string, online: boolean): void {
    this.online.set(deviceId, online);
    for (let index = 0; index < this.onlineListeners.length; index++) {
      this.onlineListeners[index](deviceId, online);
    }
  }

  private notifyRevoked(deviceId: string): void {
    for (let index = 0; index < this.revokedListeners.length; index++) {
      this.revokedListeners[index](deviceId);
    }
  }

  private caPem(caDer: string): string {
    const normalized = caDer.replace(/\s/g, '');
    const lines = normalized.match(/.{1,64}/g) ?? [];
    return '-----BEGIN CERTIFICATE-----\n' + lines.join('\n') + '\n-----END CERTIFICATE-----\n';
  }

  private writeCa(context: common.Context, deviceId: string, caDer: string): string {
    const caPath = context.filesDir + '/control-ca-' + deviceId + '.pem';
    const file = fileIo.openSync(caPath, fileIo.OpenMode.CREATE | fileIo.OpenMode.READ_WRITE | fileIo.OpenMode.TRUNC);
    try {
      fileIo.writeSync(file.fd, this.caPem(caDer));
    } finally {
      fileIo.closeSync(file.fd);
    }
    return caPath;
  }

  async connectComputer(context: common.Context, deviceId: string): Promise<boolean> {
    this.context = context;
    if (this.connections.has(deviceId)) {
      return true;
    }
    const pairing = await loadStoredPairingByDevice(deviceId);
    if (pairing === undefined) {
      return false;
    }
    let caPath = '';
    try {
      caPath = this.writeCa(context, deviceId, pairing.caDer);
    } catch (_) {
      return false;
    }
    const authHeader: ControlAuthHeader = { Authorization: 'Bearer ' + pairing.credential };
    const ws = webSocket.createWebSocket();
    const connection = new ControlConnection(deviceId, ws);
    this.connections.set(deviceId, connection);

    ws.on('open', () => {
      if (connection.closed) {
        return;
      }
      this.notifyOnline(deviceId, true);
      if (connection.pingTimer < 0) {
        connection.pingTimer = setInterval(() => {
          this.sendPing(connection);
        }, pingIntervalMs);
      }
    });
    ws.on('message', (error, data) => {
      if (error !== undefined && error !== null) {
        return;
      }
      this.handleFrame(deviceId, data);
    });
    ws.on('close', () => {
      this.teardown(connection);
    });
    ws.on('error', () => {
      this.teardown(connection);
    });

    try {
      const created = await ws.connect('wss://' + pairing.address + ':' + pairing.port + '/v1/control',
        { header: authHeader, caPath: caPath, proxy: 'no-proxy' });
      if (!created) {
        this.teardown(connection);
        return false;
      }
    } catch (_) {
      this.teardown(connection);
      return false;
    }

    return true;
  }

  private sendPing(connection: ControlConnection): void {
    if (connection.closed) {
      return;
    }
    const ping: ControlPingFrame = { type: 'ping', ts: Date.now() };
    connection.socket.send(JSON.stringify(ping)).catch(() => {
      this.teardown(connection);
    });
  }

  private handleFrame(deviceId: string, data: string | ArrayBuffer): void {
    if (typeof data !== 'string') {
      return;
    }
    let frame: ControlInboundFrame | null;
    try {
      frame = JSON.parse(data) as ControlInboundFrame | null;
    } catch (_) {
      return;
    }
    if (frame === null || typeof frame.type !== 'string') {
      return;
    }
    if (frame.type === 'revoked') {
      const revokedId = typeof frame.deviceId === 'string' ? frame.deviceId : deviceId;
      this.disconnectComputer(revokedId);
      if (this.context !== undefined) {
        removePairedComputerRecord(this.context, revokedId).catch(() => {
        });
      }
      this.notifyRevoked(revokedId);
    }
  }

  private teardown(connection: ControlConnection): void {
    if (connection.closed) {
      return;
    }
    connection.closed = true;
    if (connection.pingTimer >= 0) {
      clearInterval(connection.pingTimer);
      connection.pingTimer = -1;
    }
    const current = this.connections.get(connection.deviceId);
    if (current === connection) {
      this.connections.delete(connection.deviceId);
      this.notifyOnline(connection.deviceId, false);
    }
  }

  disconnectComputer(deviceId: string): void {
    const connection = this.connections.get(deviceId);
    if (connection === undefined) {
      this.notifyOnline(deviceId, false);
      return;
    }
    this.teardown(connection);
    connection.socket.close({ code: 1000, reason: 'client disconnect' }).catch(() => {
    });
  }

  disconnectAll(): void {
    const ids: string[] = [];
    this.connections.forEach((connection: ControlConnection, deviceId: string) => {
      ids.push(deviceId);
    });
    for (let index = 0; index < ids.length; index++) {
      this.disconnectComputer(ids[index]);
    }
  }

  async applyAutoConnectPolicy(context: common.Context): Promise<void> {
    this.context = context;
    const mode: AutoConnectMode = await loadAutoConnectMode(context);
    if (mode === 'never') {
      this.disconnectAll();
      return;
    }
    const records: PairedComputerRecord[] = await loadPairedComputerRecords(context);
    const wanted: Set<string> = new Set<string>();
    for (let index = 0; index < records.length; index++) {
      const record = records[index];
      if (mode === 'allPaired' || record.isDefault) {
        wanted.add(record.deviceId);
      }
    }
    const active: string[] = [];
    this.connections.forEach((connection: ControlConnection, deviceId: string) => {
      active.push(deviceId);
    });
    for (let index = 0; index < active.length; index++) {
      if (!wanted.has(active[index])) {
        this.disconnectComputer(active[index]);
      }
    }
    const targets: string[] = [];
    wanted.forEach((deviceId: string) => {
      targets.push(deviceId);
    });
    for (let index = 0; index < targets.length; index++) {
      if (!this.connections.has(targets[index])) {
        await this.connectComputer(context, targets[index]).catch(() => false);
      }
    }
  }
}

export function controlChannelManager(): ControlChannelManager {
  return ControlChannelManager.shared();
}
