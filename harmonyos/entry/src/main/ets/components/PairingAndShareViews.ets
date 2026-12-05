import { ScanMockCase, ScreenShareStatus } from '../model/FrontendModels';

function scanCaseLabel(c: ScanMockCase): string {
  if (c === 'valid') {
    return '解析成功';
  }
  if (c === 'expired') {
    return '已过期';
  }
  if (c === 'invalidFormat') {
    return '格式不支持';
  }
  return '相机被拒绝';
}

function shareStatusLabel(s: ScreenShareStatus): string {
  if (s === 'awaitingConsent') {
    return '等待授权';
  }
  if (s === 'connecting') {
    return '连接中';
  }
  if (s === 'streaming') {
    return '共享中';
  }
  if (s === 'failed') {
    return '权限拒绝';
  }
  if (s === 'stopped') {
    return '已结束';
  }
  return '未开始';
}

function shareStatusIcon(s: ScreenShareStatus): string {
  if (s === 'streaming') {
    return '▶';
  }
  if (s === 'connecting') {
    return '…';
  }
  if (s === 'awaitingConsent') {
    return '?';
  }
  if (s === 'failed') {
    return '!';
  }
  if (s === 'stopped') {
    return '■';
  }
  return '○';
}

function scanHint(c: ScanMockCase): string {
  if (c === 'expired') {
    return '二维码已过期，请在电脑端刷新后重新扫描。';
  }
  if (c === 'invalidFormat') {
    return '二维码格式不受支持，请使用鸿窗互联生成的配对码。';
  }
  return '相机权限被拒绝，请前往系统设置开启后重试。';
}

@Component
export struct ScanConfirmView {
  @Prop scanCase: ScanMockCase = 'valid';
  onSwitchCase: (c: ScanMockCase) => void = () => {};
  onConfirmPair: () => void = () => {};
  onOpenRealDiag: () => void = () => {};

  private cases: ScanMockCase[] = ['valid', 'expired', 'invalidFormat', 'permissionDenied'];

  build() {
    Column({ space: 16 }) {
      Row({ space: 8 }) {
        ForEach(this.cases, (c: ScanMockCase) => {
          Button(scanCaseLabel(c))
            .fontSize(12)
            .height(32)
            .backgroundColor(this.scanCase === c ? '#0A59F7' : '#E6E8EB')
            .fontColor(this.scanCase === c ? Color.White : '#333333')
            .onClick(() => this.onSwitchCase(c))
        }, (c: ScanMockCase) => c)
      }
      .width('100%')
      .justifyContent(FlexAlign.Start)

      Column({ space: 12 }) {
        if (this.scanCase === 'valid') {
          Text('演示电脑 192.168.1.20:8443')
            .fontSize(16)
            .fontWeight(FontWeight.Bold)
          Text('一次性令牌有效，配对后立即失效。')
            .fontSize(13)
            .fontColor('#666666')
          Button('确认配对')
            .id('mock-pair-confirm')
            .width('100%')
            .height(44)
            .backgroundColor('#0A59F7')
            .onClick(() => this.onConfirmPair())
        } else {
          Text(scanCaseLabel(this.scanCase))
            .fontSize(16)
            .fontWeight(FontWeight.Bold)
          Text(scanHint(this.scanCase))
            .fontSize(13)
            .fontColor('#666666')
        }
      }
      .alignItems(HorizontalAlign.Start)
      .width('100%')
      .padding(16)
      .borderRadius(12)
      .backgroundColor('#F5F6F8')

      Button('打开真实扫码诊断')
        .width('100%')
        .height(40)
        .backgroundColor('#E6E8EB')
        .fontColor('#333333')
        .onClick(() => this.onOpenRealDiag())
    }
    .width('100%')
    .padding(16)
  }
}

@Component
export struct ScreenShareView {
  @Prop shareStatus: ScreenShareStatus = 'idle';
  @Prop shareReason: string = '';
  @Prop targetName: string = '演示电脑';
  onSetStatus: (s: ScreenShareStatus, r: string) => void = () => {};
  onStopShare: () => void = () => {};

  private statuses: ScreenShareStatus[] =
    ['awaitingConsent', 'connecting', 'streaming', 'failed', 'stopped'];

  build() {
    Column({ space: 16 }) {
      Row({ space: 8 }) {
        ForEach(this.statuses, (s: ScreenShareStatus) => {
          Button(shareStatusLabel(s))
            .fontSize(12)
            .height(32)
            .backgroundColor(this.shareStatus === s ? '#0A59F7' : '#E6E8EB')
            .fontColor(this.shareStatus === s ? Color.White : '#333333')
            .onClick(() => this.onSetStatus(s, this.shareReason))
        }, (s: ScreenShareStatus) => s)
      }
      .width('100%')

      Column({ space: 10 }) {
        Text(shareStatusIcon(this.shareStatus))
          .fontSize(36)
          .fontColor('#0A59F7')
        Text(this.targetName)
          .fontSize(16)
          .fontWeight(FontWeight.Bold)
        Text(shareStatusLabel(this.shareStatus))
          .fontSize(13)
          .fontColor('#666666')
        Text('单向共享：仅电脑看到手机屏幕，手机无声播放。')
          .fontSize(12)
          .fontColor('#999999')
        Text('结束共享后自动清屏，不保留画面。')
          .fontSize(12)
          .fontColor('#999999')
        if (this.shareStatus === 'failed' && this.shareReason.length > 0) {
          Text(this.shareReason)
            .fontSize(12)
            .fontColor('#E84026')
        }
      }
      .alignItems(HorizontalAlign.Center)
      .width('100%')
      .padding(16)
      .borderRadius(12)
      .backgroundColor('#F5F6F8')

      if (this.shareStatus === 'streaming') {
        Button('停止共享')
          .id('stop-screen-share')
          .width('100%')
          .height(44)
          .backgroundColor('#E84026')
          .onClick(() => this.onStopShare())
      } else {
        Button('发起屏幕共享')
          .width('100%')
          .height(44)
          .backgroundColor('#0A59F7')
          .onClick(() => this.onSetStatus('awaitingConsent', ''))
      }
    }
    .width('100%')
    .padding(16)
  }
}
