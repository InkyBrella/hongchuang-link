import {
  buildScenarioData,
  DeviceItem,
  DraftKind,
  MockScenario,
  NotificationSourceItem,
  PasteMockCase,
  ScanMockCase,
  ScreenShareStatus,
  SendDraft,
  simulatePasteRead,
  TransferItem
} from '../model/FrontendModels';
import { ScanConfirmView, ScreenShareView } from '../components/PairingAndShareViews';
import { SendConfirmView, SettingsPrivacyView } from '../components/SendAndSettingsViews';
import { DeviceDetailView, DevicesTabView, ReceiveShareView, TransfersTabView } from '../components/TabsAndDetailViews';
import { DiagnosticsView } from '../diagnostics/DiagnosticsView';
import { loadPairingSummary, SavedPairingSummary } from '../pairing/PairingAsset';

interface ScenarioOption {
  key: MockScenario;
  label: string;
}

@Entry
@Component
struct Index {
  @State private navStack: NavPathStack = new NavPathStack();
  @State private currentTab: number = 0;
  @State private scenario: MockScenario = 'ready';
  @State private bannerHint: string = '';
  @State private devices: DeviceItem[] = [];
  @State private transfers: TransferItem[] = [];
  @State private draft: SendDraft = {
    kind: 'empty',
    title: '',
    content: '',
    sizeText: '',
    sourceLabel: '',
    targetDeviceId: '',
    sendStatus: 'empty',
    statusMessage: ''
  };
  @State private shareStatus: ScreenShareStatus = 'idle';
  @State private shareReason: string = '';
  @State private notifications: NotificationSourceItem[] = [];
  @State private scanCase: ScanMockCase = 'valid';
  @State private pasteCase: PasteMockCase = 'normalText';
  @State private savedPairing: SavedPairingSummary | undefined = undefined;
  @State private loadingPairing: boolean = false;

  private scenarios: ScenarioOption[] = [
    { key: 'ready', label: '在线' },
    { key: 'empty', label: '空状态' },
    { key: 'offline', label: '离线' },
    { key: 'permissionDenied', label: '权限拒绝' },
    { key: 'failed', label: '异常/失败' }
  ];

  aboutToAppear(): void {
    this.applyScenario('ready');
    this.refreshSavedPairing();
  }

  private async refreshSavedPairing(): Promise<void> {
    if (this.loadingPairing) {
      return;
    }
    this.loadingPairing = true;
    try {
      this.savedPairing = await loadPairingSummary();
    } catch (_) {
      this.savedPairing = undefined;
    } finally {
      this.loadingPairing = false;
    }
  }

  private applyScenario(next: MockScenario): void {
    const snap = buildScenarioData(next);
    this.scenario = snap.scenario;
    this.bannerHint = snap.bannerHint;
    this.devices = snap.devices;
    this.transfers = snap.transfers;
    this.draft = snap.defaultDraft;
    this.shareStatus = snap.screenShareStatus;
    this.shareReason = snap.screenShareReason;
    this.notifications = snap.notifications;
  }

  private openRoute(route: string): void {
    if (route === 'ScanConfirm') {
      this.navStack.pushPathByName('PairAndUpload', '');
      return;
    }
    if (route === 'SendConfirm' && this.draft.targetDeviceId.length === 0 && this.devices.length > 0) {
      this.draft.targetDeviceId = this.devices[0].id;
    }
    this.navStack.pushPathByName(route, '');
  }

  private handlePasteSuccess(): void {
    const res = simulatePasteRead(this.pasteCase);
    if (res.ok) {
      const targetId = this.draft.targetDeviceId.length > 0
        ? this.draft.targetDeviceId
        : (this.devices.length > 0 ? this.devices[0].id : '');
      this.draft = {
        kind: res.kind,
        title: res.title,
        content: res.content,
        sizeText: `${res.content.length} 字符`,
        sourceLabel: '点击 PasteButton 读取',
        targetDeviceId: targetId,
        sendStatus: 'ready',
        statusMessage: '已生成草稿预览，请核对目标电脑后点「确认发送」。'
      };
    } else {
      this.draft = {
        kind: this.draft.kind,
        title: this.draft.title,
        content: this.draft.content,
        sizeText: this.draft.sizeText,
        sourceLabel: this.draft.sourceLabel,
        targetDeviceId: this.draft.targetDeviceId,
        sendStatus: 'failed',
        statusMessage: res.errorHint
      };
    }
  }

  private handleSimulateShare(kind: DraftKind): void {
    const targetId = this.devices.length > 0 ? this.devices[0].id : '';
    if (kind === 'link') {
      this.draft = {
        kind: 'link',
        title: '系统分享链接预览',
        content: 'https://developer.huawei.com/consumer/cn/harmonyos/',
        sizeText: '50 B',
        sourceLabel: '系统分享（浏览器）',
        targetDeviceId: targetId,
        sendStatus: 'ready',
        statusMessage: '系统分享内容已进入预览，未自动发送。'
      };
    } else {
      this.draft = {
        kind: 'file',
        title: '测试截图_20261205.png',
        content: '图片文件预览（1920×1080）',
        sizeText: '2.8 MB',
        sourceLabel: '系统分享（图库）',
        targetDeviceId: targetId,
        sendStatus: 'ready',
        statusMessage: '系统分享文件已进入预览，未自动发送。'
      };
    }
  }

  private handleSendDraft(): void {
    if (this.draft.kind === 'empty' && this.draft.content.trim().length === 0) {
      this.draft.statusMessage = '草稿为空，请先点击粘贴或带入分享内容。';
      return;
    }
    const target = this.devices.find((d: DeviceItem) => d.id === this.draft.targetDeviceId);
    if (target === undefined) {
      this.draft.statusMessage = '请先配对并选择目标电脑。';
      return;
    }
    if (target.state !== 'online') {
      this.draft.sendStatus = 'failed';
      this.draft.statusMessage = `目标「${target.displayName}」当前离线，发送失败；已保留当前预览供恢复后手动重试。`;
      return;
    }
    this.draft.sendStatus = 'sent';
    this.draft.statusMessage = `已提交至「${target.displayName}」（M0 假数据确认完成）。`;
  }

  private handleTransferAction(id: string, act: string): void {
    const next: TransferItem[] = [];
    for (let i = 0; i < this.transfers.length; i++) {
      const item = this.transfers[i];
      if (item.id === id) {
        if (act === 'cancel') {
          next.push({
            id: item.id, fileName: item.fileName, sizeText: item.sizeText, isSend: item.isSend,
            deviceName: item.deviceName, progress: item.progress, speedText: '已取消',
            status: 'canceled', errorCategory: 'canceled', errorHint: '用户已取消该任务。'
          });
        } else {
          next.push({
            id: item.id, fileName: item.fileName, sizeText: item.sizeText, isSend: item.isSend,
            deviceName: item.deviceName, progress: 15, speedText: '重新传输中 2.1 MB/s',
            status: 'transferring', errorCategory: '', errorHint: ''
          });
        }
      } else {
        next.push(item);
      }
    }
    this.transfers = next;
  }

  private routeTitle(name: string): string {
    if (name === 'PairAndUpload') {
      return '配对与文件互传';
    }
    if (name === 'ReceiveShare') {
      return '接收电脑分享';
    }
    if (name === 'ScanConfirm') {
      return '扫码与确认配对';
    }
    if (name === 'DeviceDetail') {
      return '设备详情';
    }
    if (name === 'SendConfirm') {
      return '发送确认';
    }
    if (name === 'ScreenShare') {
      return '共享屏幕状态';
    }
    if (name === 'Settings') {
      return '设置与隐私';
    }
    return '开发诊断（M0 探针）';
  }

  @Builder
  TabBuilder(title: string, idx: number, testId: string) {
    Column({ space: 4 }) {
      Text(title)
        .fontSize(15)
        .fontWeight(this.currentTab === idx ? FontWeight.Bold : FontWeight.Normal)
        .fontColor(this.currentTab === idx ? '#0A59F7' : '#5B6777')
    }
    .id(testId)
    .width('100%')
    .height('100%')
    .justifyContent(FlexAlign.Center)
  }

  @Builder
  PageRouter(name: string) {
    NavDestination() {
      if (name === 'Diagnostics' || name === 'PairAndUpload') {
        DiagnosticsView({ pairingOnly: name === 'PairAndUpload' })
      } else {
        Scroll() {
          if (name === 'ScanConfirm') {
            ScanConfirmView({
              scanCase: this.scanCase,
              onSwitchCase: (c: ScanMockCase) => { this.scanCase = c; },
              onConfirmPair: () => {
                this.applyScenario('ready');
                this.navStack.pop();
              },
              onOpenRealDiag: () => { this.openRoute('PairAndUpload'); }
            })
          } else if (name === 'ReceiveShare') {
            ReceiveShareView({
              hasPairing: this.savedPairing !== undefined,
              pairedEndpoint: this.savedPairing !== undefined ? `${this.savedPairing.address}:${this.savedPairing.port}` : '',
              pairedDeviceId: this.savedPairing !== undefined ? this.savedPairing.deviceId : '',
              onOpenPair: () => { this.openRoute('PairAndUpload'); },
              onRefreshPairing: () => { this.refreshSavedPairing(); }
            })
          } else if (name === 'DeviceDetail') {
            if (this.devices.length > 0) {
              DeviceDetailView({
                device: this.devices[0],
                onOpenRoute: (r: string) => { this.openRoute(r); },
                onUnpair: () => {
                  this.applyScenario('empty');
                  this.navStack.pop();
                }
              })
            } else {
              Column({ space: 12 }) {
                Text('当前没有已配对设备。').fontSize(14).fontColor('#666666')
                Button('去扫码配对').onClick(() => { this.openRoute('ScanConfirm'); })
              }.padding(20)
            }
          } else if (name === 'SendConfirm') {
            SendConfirmView({
              draft: $draft,
              devices: this.devices,
              pasteCase: this.pasteCase,
              onSwitchPasteCase: (c: PasteMockCase) => { this.pasteCase = c; },
              onPasteSuccess: () => { this.handlePasteSuccess(); },
              onPasteDeny: () => { this.draft.statusMessage = '粘贴授权未通过，未读取剪贴板。'; },
              onSimulateShare: (k: DraftKind) => { this.handleSimulateShare(k); },
              onSendDraft: () => { this.handleSendDraft(); },
              onClearDraft: () => {
                this.draft = {
                  kind: 'empty', title: '', content: '', sizeText: '', sourceLabel: '',
                  targetDeviceId: this.draft.targetDeviceId, sendStatus: 'empty', statusMessage: '草稿已清空。'
                };
              }
            })
          } else if (name === 'ScreenShare') {
            ScreenShareView({
              shareStatus: this.shareStatus,
              shareReason: this.shareReason,
              targetName: this.devices.length > 0 ? this.devices[0].displayName : '演示电脑',
              onSetStatus: (s: ScreenShareStatus, r: string) => {
                this.shareStatus = s;
                this.shareReason = s === 'failed' && r.length === 0 ? '系统屏幕采集授权被拒绝或连接中断。' : r;
              },
              onStopShare: () => {
                this.shareStatus = 'stopped';
                this.shareReason = '已主动停止屏幕共享，电脑端画面已清空。';
              }
            })
          } else if (name === 'Settings') {
            SettingsPrivacyView({
              devices: this.devices,
              notifications: $notifications,
              onUnpairDevice: (_id: string) => { this.applyScenario('empty'); },
              onOpenDiagnostics: () => { this.openRoute('Diagnostics'); }
            })
          }
        }
        .width('100%')
        .height('100%')
        .align(Alignment.Top)
      }
    }
    .title(this.routeTitle(name))
    .backgroundColor('#F5F7FB')
    .onShown(() => { this.refreshSavedPairing(); })
  }

  build() {
    Navigation(this.navStack) {
      Column({ space: 8 }) {
        Row({ space: 8 }) {
          Image($r('app.media.app_icon'))
            .width(28)
            .height(28)
            .objectFit(ImageFit.Contain)
            .draggable(false)
          Text('鸿窗互联')
            .fontSize(22)
            .fontWeight(FontWeight.Bold)
            .fontColor('#182431')
          Blank()
          Button('设置')
            .id('open-settings')
            .fontSize(12)
            .height(30)
            .backgroundColor('#E6E8EB')
            .fontColor('#182431')
            .onClick(() => { this.openRoute('Settings'); })
          Button('开发诊断')
            .id('open-diagnostics')
            .fontSize(12)
            .height(30)
            .backgroundColor('#DCE8FF')
            .fontColor('#0A59F7')
            .onClick(() => { this.openRoute('Diagnostics'); })
        }
        .width('100%')
        .padding({ left: 16, right: 16, top: 12 })

        Row({ space: 6 }) {
          ForEach(this.scenarios, (opt: ScenarioOption) => {
            Button(opt.label)
              .id(`scenario-${opt.key}`)
              .fontSize(11)
              .height(28)
              .padding({ left: 10, right: 10 })
              .backgroundColor(this.scenario === opt.key ? '#0A59F7' : '#E6E8EB')
              .fontColor(this.scenario === opt.key ? '#FFFFFF' : '#333333')
              .onClick(() => { this.applyScenario(opt.key); })
          }, (opt: ScenarioOption) => opt.key)
        }
        .width('100%')
        .padding({ left: 16, right: 16 })

        Text(this.bannerHint)
          .fontSize(12)
          .fontColor('#465367')
          .width('100%')
          .padding({ left: 16, right: 16 })

        if (this.shareStatus === 'streaming' || this.shareStatus === 'connecting' || this.shareStatus === 'awaitingConsent') {
          Row({ space: 8 }) {
            Text(this.shareStatus === 'streaming' ? '● 正在向电脑共享屏幕' : '● 屏幕共享准备中…')
              .fontSize(12)
              .fontColor('#FFFFFF')
              .layoutWeight(1)
              .onClick(() => { this.openRoute('ScreenShare'); })
            Button('停止')
              .fontSize(11)
              .height(26)
              .backgroundColor('#FFFFFF')
              .fontColor('#D93026')
              .onClick(() => {
                this.shareStatus = 'stopped';
                this.shareReason = '已从顶部状态条停止共享。';
              })
          }
          .width('100%')
          .padding({ left: 16, right: 16, top: 6, bottom: 6 })
          .backgroundColor('#D93026')
        }

        Tabs({ barPosition: BarPosition.End, index: this.currentTab }) {
          TabContent() {
            Scroll() {
              DevicesTabView({
                devices: this.devices,
                hasPairing: this.savedPairing !== undefined,
                pairedEndpoint: this.savedPairing !== undefined ? `${this.savedPairing.address}:${this.savedPairing.port}` : '',
                onOpenRoute: (r: string) => { this.openRoute(r); }
              })
            }
            .width('100%')
            .height('100%')
            .align(Alignment.Top)
          }
          .tabBar(this.TabBuilder('设备', 0, 'tab-devices'))

          TabContent() {
            Scroll() {
              TransfersTabView({
                transfers: this.transfers,
                hasPairing: this.savedPairing !== undefined,
                pairedEndpoint: this.savedPairing !== undefined ? `${this.savedPairing.address}:${this.savedPairing.port}` : '',
                onAction: (id: string, act: string) => { this.handleTransferAction(id, act); },
                onOpenRoute: (r: string) => { this.openRoute(r); }
              })
            }
            .width('100%')
            .height('100%')
            .align(Alignment.Top)
          }
          .tabBar(this.TabBuilder('传输', 1, 'tab-transfers'))
        }
        .layoutWeight(1)
        .onChange((idx: number) => { this.currentTab = idx; })
      }
      .width('100%')
      .height('100%')
      .backgroundColor('#F5F7FB')
    }
    .mode(NavigationMode.Stack)
    .hideTitleBar(true)
    .onNavBarStateChange((isVisible: boolean) => { if (isVisible) { this.refreshSavedPairing(); } })
    .navDestination(this.PageRouter)
  }
}
