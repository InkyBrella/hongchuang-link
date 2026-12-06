import { ScreenShareStatus } from '../model/FrontendModels';

function shareStatusLabel(s: ScreenShareStatus): string {
  if (s === 'awaitingConsent') {
    return '等待系统授权';
  }
  if (s === 'connecting') {
    return '连接中';
  }
  if (s === 'streaming') {
    return '共享中';
  }
  if (s === 'stopping') {
    return '正在停止';
  }
  if (s === 'failed') {
    return '共享失败';
  }
  if (s === 'stopped') {
    return '已结束';
  }
  return '未开始';
}

@Component
export struct ScreenShareView {
  @Prop hasPairing: boolean = false;
  @Prop pairedEndpoint: string = '';
  @Prop shareStatus: ScreenShareStatus = 'idle';
  @Prop shareReason: string = '';
  onRequestShare: () => void = () => {};
  onStopShare: () => void = () => {};

  build() {
    Column({ space: 16 }) {
      Column({ space: 10 }) {
        Text('目标电脑')
          .fontSize(12)
          .fontColor('#666666')
        Text(this.hasPairing ? this.pairedEndpoint : '尚未配对电脑')
          .fontSize(16)
          .fontWeight(FontWeight.Medium)
        Text(shareStatusLabel(this.shareStatus))
          .fontSize(13)
          .fontColor('#0A59F7')
        Text('单向无声共享：仅电脑看到手机屏幕，手机不播放声音。')
          .fontSize(13)
          .fontColor('#666666')
        Text('每次发起均由系统弹窗授权屏幕采集；结束共享后自动清屏，不保留画面。')
          .fontSize(13)
          .fontColor('#666666')
        if (this.shareReason.length > 0) {
          Text(this.shareReason)
            .fontSize(13)
            .fontColor('#0A59F7')
        }
      }
      .width('100%')
      .padding(16)
      .borderRadius(12)
      .backgroundColor('#FFFFFF')
      .alignItems(HorizontalAlign.Start)

      if (this.shareStatus === 'streaming') {
        Button('停止共享')
          .id('stop-screen-share')
          .width('100%')
          .height(44)
          .backgroundColor('#D93026')
          .onClick(() => this.onStopShare())
      } else {
        Button('发起屏幕共享')
          .id('request-screen-share')
          .width('100%')
          .height(44)
          .backgroundColor('#0A59F7')
          .onClick(() => this.onRequestShare())
      }
    }
    .width('100%')
    .padding(16)
    .alignItems(HorizontalAlign.Start)
  }
}
