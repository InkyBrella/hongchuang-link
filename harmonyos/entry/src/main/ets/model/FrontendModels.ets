export type DraftKind = 'empty' | 'text' | 'link' | 'file';

export interface SendDraft {
  kind: DraftKind;
  title: string;
  content: string;
  sizeText: string;
  sourceLabel: string;
  sendStatus: string;
  statusMessage: string;
}

export type ScreenShareStatus = 'idle' | 'awaitingConsent' | 'connecting' | 'streaming' | 'stopping' | 'stopped' | 'failed';

export interface NotificationSourceItem {
  id: string;
  title: string;
  subtitle: string;
  stateLabel: string;
  canToggle: boolean;
  enabled: boolean;
}

export interface AutoConnectOption {
  mode: string;
  label: string;
}

export function createAutoConnectOptions(): AutoConnectOption[] {
  return [
    { mode: 'never', label: '从不自动连接' },
    { mode: 'defaultOnly', label: '仅默认设备' },
    { mode: 'allPaired', label: '所有已配对设备' }
  ];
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

export function createDefaultNotifications(): NotificationSourceItem[] {
  return [
    makeNotification('source-transfer', '文件传输', '接收与发送完成提醒', '已开启', true, true),
    makeNotification('source-screenshare', '屏幕共享', '投屏请求与状态提醒', '已开启', true, true),
    makeNotification('source-pomodoro', '番茄钟', '专注完成事件提醒', '已开启', true, true)
  ];
}
