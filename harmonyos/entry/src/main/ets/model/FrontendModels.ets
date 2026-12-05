export type MockScenario = 'ready' | 'empty' | 'offline' | 'permissionDenied' | 'failed';

export type DeviceState = 'unpaired' | 'pairing' | 'online' | 'offline' | 'revoked';

export interface DeviceItem {
  id: string;
  displayName: string;
  address: string;
  port: string;
  state: DeviceState;
  lastSeen: string;
  failureCategory: string;
  failureMessage: string;
}

export type TransferStatus = 'queued' | 'transferring' | 'waitingNetwork' | 'verifying' | 'completed' | 'failed' | 'canceled';

export interface TransferItem {
  id: string;
  fileName: string;
  sizeText: string;
  isSend: boolean;
  deviceName: string;
  progress: number;
  speedText: string;
  status: TransferStatus;
  errorCategory: string;
  errorHint: string;
}

export type DraftKind = 'empty' | 'text' | 'link' | 'file';

export type PasteMockCase = 'normalText' | 'sampleLink' | 'synthCode' | 'emptyBoard' | 'nonText' | 'overLimit' | 'readFailed';

export interface SendDraft {
  kind: DraftKind;
  title: string;
  content: string;
  sizeText: string;
  sourceLabel: string;
  targetDeviceId: string;
  sendStatus: string;
  statusMessage: string;
}

export type ScreenShareStatus = 'idle' | 'awaitingConsent' | 'connecting' | 'streaming' | 'stopping' | 'stopped' | 'failed';

export type ScanMockCase = 'valid' | 'expired' | 'invalidFormat' | 'permissionDenied';

export interface NotificationSourceItem {
  id: string;
  title: string;
  subtitle: string;
  stateLabel: string;
  canToggle: boolean;
  enabled: boolean;
}

export interface ScenarioData {
  scenario: MockScenario;
  label: string;
  bannerHint: string;
  devices: DeviceItem[];
  transfers: TransferItem[];
  defaultDraft: SendDraft;
  screenShareStatus: ScreenShareStatus;
  screenShareReason: string;
  notifications: NotificationSourceItem[];
}

export interface PasteSimResult {
  ok: boolean;
  kind: DraftKind;
  title: string;
  content: string;
  errorHint: string;
}

function makeDevice(id: string, displayName: string, address: string, port: string, state: DeviceState,
  lastSeen: string, failureCategory: string, failureMessage: string): DeviceItem {
  return {
    id: id,
    displayName: displayName,
    address: address,
    port: port,
    state: state,
    lastSeen: lastSeen,
    failureCategory: failureCategory,
    failureMessage: failureMessage
  };
}

function makeTransfer(id: string, fileName: string, sizeText: string, isSend: boolean, deviceName: string,
  progress: number, speedText: string, status: TransferStatus, errorCategory: string, errorHint: string): TransferItem {
  return {
    id: id,
    fileName: fileName,
    sizeText: sizeText,
    isSend: isSend,
    deviceName: deviceName,
    progress: progress,
    speedText: speedText,
    status: status,
    errorCategory: errorCategory,
    errorHint: errorHint
  };
}

function makeDraft(kind: DraftKind, title: string, content: string, sizeText: string, sourceLabel: string,
  targetDeviceId: string, sendStatus: string, statusMessage: string): SendDraft {
  return {
    kind: kind,
    title: title,
    content: content,
    sizeText: sizeText,
    sourceLabel: sourceLabel,
    targetDeviceId: targetDeviceId,
    sendStatus: sendStatus,
    statusMessage: statusMessage
  };
}

function makeNotification(id: string, title: string, subtitle: string, stateLabel: string,
  canToggle: boolean, enabled: boolean): NotificationSourceItem {
  return {
    id: id,
    title: title,
    subtitle: subtitle,
    stateLabel: stateLabel,
    canToggle: canToggle,
    enabled: enabled
  };
}

function defaultNotifications(enabled: boolean): NotificationSourceItem[] {
  return [
    makeNotification('source-transfer', '文件传输', '接收与发送完成提醒', enabled ? '已开启' : '已关闭', true, enabled),
    makeNotification('source-screenshare', '屏幕共享', '投屏请求与状态提醒', enabled ? '已开启' : '已关闭', true, enabled),
    makeNotification('source-pomodoro', '番茄钟', '专注完成事件提醒', enabled ? '已开启' : '已关闭', true, enabled)
  ];
}

function readyDevices(): DeviceItem[] {
  return [
    makeDevice('sample-pc', '演示电脑', '192.168.1.20', '8080', 'online', '刚刚', '', '')
  ];
}

function readyTransfers(): TransferItem[] {
  return [
    makeTransfer('transfer-send-1', '会议纪要.pdf', '2.4 MB', true, '演示电脑', 100, '已完成', 'completed', '', ''),
    makeTransfer('transfer-recv-1', '设计稿_v3.png', '8.1 MB', false, '演示电脑', 62, '3.2 MB/s', 'transferring', '', ''),
    makeTransfer('transfer-verify-1', '季度报告.docx', '5.6 MB', true, '演示电脑', 88, '正在校验 SHA-256', 'verifying', '', ''),
    makeTransfer('transfer-queue-1', '安装包.zip', '128 MB', true, '演示电脑', 0, '等待中', 'queued', '', '')
  ];
}

export function buildScenarioData(scenario: MockScenario): ScenarioData {
  if (scenario === 'ready') {
    return {
      scenario: 'ready',
      label: '演示电脑在线',
      bannerHint: '演示电脑已连接，可以开始互传与投屏。',
      devices: readyDevices(),
      transfers: readyTransfers(),
      defaultDraft: makeDraft('empty', '', '', '', '', 'sample-pc', 'empty', ''),
      screenShareStatus: 'idle',
      screenShareReason: '',
      notifications: defaultNotifications(true)
    };
  }
  if (scenario === 'empty') {
    const devices: DeviceItem[] = [];
    const transfers: TransferItem[] = [];
    return {
      scenario: 'empty',
      label: '空状态',
      bannerHint: '尚未连接任何电脑，请扫描配对码或等待发现。',
      devices: devices,
      transfers: transfers,
      defaultDraft: makeDraft('empty', '', '', '', '', '', 'empty', ''),
      screenShareStatus: 'idle',
      screenShareReason: '',
      notifications: defaultNotifications(true)
    };
  }
  if (scenario === 'offline') {
    const devices: DeviceItem[] = [
      makeDevice('sample-pc', '演示电脑', '192.168.1.20', '8080', 'offline', '12 分钟前', '',
        '电脑当前离线，地址可能已变化，请重新扫码或更新地址。')
    ];
    const transfers: TransferItem[] = [
      makeTransfer('transfer-wait-1', '演示视频.mp4', '256 MB', true, '演示电脑', 34, '网络中断', 'waitingNetwork',
        'networkLost', '等待网络恢复后自动重试。'),
      makeTransfer('transfer-done-1', '说明文档.txt', '4.2 KB', true, '演示电脑', 100, '已完成', 'completed', '', '')
    ];
    return {
      scenario: 'offline',
      label: '电脑离线',
      bannerHint: '演示电脑离线，地址可能已变化，请重新扫码或更新 IPv4 地址后重试。',
      devices: devices,
      transfers: transfers,
      defaultDraft: makeDraft('text', '待发送文本', '离线时暂存，联网后重试。', '32 B', '剪贴板', 'sample-pc', 'waitingNetwork',
        '等待网络恢复后重试。'),
      screenShareStatus: 'failed',
      screenShareReason: '电脑离线，无法建立投屏连接。',
      notifications: defaultNotifications(true)
    };
  }
  if (scenario === 'permissionDenied') {
    const devices: DeviceItem[] = [];
    const transfers: TransferItem[] = [];
    return {
      scenario: 'permissionDenied',
      label: '权限拒绝',
      bannerHint: '通知权限被拒绝，收件箱仍可使用，但不会收到系统提醒。',
      devices: devices,
      transfers: transfers,
      defaultDraft: makeDraft('empty', '', '', '', '', '', 'permissionDenied', '未授予通知权限。'),
      screenShareStatus: 'failed',
      screenShareReason: '屏幕采集权限被拒绝，请在系统设置中授权后重试。',
      notifications: [
        makeNotification('source-transfer', '文件传输', '接收与发送完成提醒', '权限被拒绝', false, false),
        makeNotification('source-screenshare', '屏幕共享', '投屏请求与状态提醒', '权限被拒绝', false, false),
        makeNotification('source-pomodoro', '番茄钟', '专注完成事件提醒', '权限被拒绝', false, false)
      ]
    };
  }
  const devices: DeviceItem[] = [];
  const transfers: TransferItem[] = [
    makeTransfer('transfer-fail-checksum', '存档备份.bin', '512 MB', false, '演示电脑', 100, '校验失败', 'failed',
      'checksumMismatch', '接收文件校验和不一致，请重新传输。'),
    makeTransfer('transfer-fail-disk', '超长文件名的项目归档资料_2026年第四季度_完整版本_最终确认稿.tar.gz', '2.1 GB', false,
      '演示电脑', 0, '空间不足', 'failed', 'diskFull', '磁盘剩余空间不足，请清理后重试。'),
    makeTransfer('transfer-fail-generic', '演示素材.mov', '640 MB', true, '演示电脑', 47, '传输失败', 'failed',
      'transportError', '连接中断，请稍后重试。')
  ];
  return {
    scenario: 'failed',
    label: '校验失败',
    bannerHint: '部分传输失败，可查看原因后重试。',
    devices: devices,
    transfers: transfers,
    defaultDraft: makeDraft('file', '超长文件名的项目归档资料_2026年第四季度_完整版本_最终确认稿.tar.gz', '', '2.1 GB',
      '文件选择器', 'sample-pc', 'failed', '磁盘剩余空间不足。'),
    screenShareStatus: 'failed',
    screenShareReason: '投屏校验失败，请检查网络后重试。',
    notifications: defaultNotifications(false)
  };
}

export function simulatePasteRead(mode: PasteMockCase): PasteSimResult {
  if (mode === 'normalText') {
    return {
      ok: true,
      kind: 'text',
      title: '剪贴板文本',
      content: '这是一段合成演示文本，不包含任何真实隐私信息。',
      errorHint: ''
    };
  }
  if (mode === 'sampleLink') {
    return {
      ok: true,
      kind: 'link',
      title: '示例链接',
      content: 'https://example.com/hongchuang/demo',
      errorHint: ''
    };
  }
  if (mode === 'synthCode') {
    return {
      ok: true,
      kind: 'text',
      title: '合成验证码',
      content: '842910（合成测试验证码）',
      errorHint: ''
    };
  }
  if (mode === 'emptyBoard') {
    return {
      ok: false,
      kind: 'empty',
      title: '',
      content: '',
      errorHint: '剪贴板为空，请先复制内容。'
    };
  }
  if (mode === 'nonText') {
    return {
      ok: false,
      kind: 'empty',
      title: '',
      content: '',
      errorHint: '剪贴板内容不是文本，暂不支持读取。'
    };
  }
  if (mode === 'overLimit') {
    return {
      ok: false,
      kind: 'text',
      title: '剪贴板文本',
      content: '',
      errorHint: '剪贴板文本超过大小上限，请缩短后重试。'
    };
  }
  return {
    ok: false,
    kind: 'empty',
    title: '',
    content: '',
    errorHint: '读取剪贴板失败，请稍后重试。'
  };
}
