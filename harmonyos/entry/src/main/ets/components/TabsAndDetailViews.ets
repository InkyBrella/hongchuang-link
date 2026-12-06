import { DownloadPanel } from '../download/DownloadPanel';

@Component
export struct ReceiveShareView {
  @Prop hasPairing: boolean = false;
  @Prop pairedEndpoint: string = '';
  @Prop pairedDeviceId: string = '';
  onOpenPair: () => void = () => {};
  onRefreshPairing: () => void = () => {};
  @State private isDownloading: boolean = false;

  build() {
    Column({ space: 12 }) {
      if (!this.hasPairing) {
        Column({ space: 12 }) {
          Text('当前尚未配对 Windows 电脑')
            .fontSize(16)
            .fontWeight(FontWeight.Medium)
          Text('请先扫描电脑端生成的配对二维码完成连接，配对后即可在此查找并下载电脑分享的文件。')
            .fontSize(13)
            .fontColor('#666666')
          Row({ space: 8 }) {
            Button('去扫码配对')
              .id('receive-go-pair')
              .onClick(() => this.onOpenPair())
            Button('刷新配对状态')
              .id('receive-refresh-pair')
              .backgroundColor('#E6E8EB')
              .fontColor('#182431')
              .onClick(() => this.onRefreshPairing())
          }
        }
        .width('100%')
        .padding(16)
        .backgroundColor('#FFFFFF')
        .borderRadius(12)
        .alignItems(HorizontalAlign.Start)
      } else {
        Column({ space: 10 }) {
          Text(`已配对电脑：${this.pairedEndpoint}`)
            .fontSize(16)
            .fontWeight(FontWeight.Medium)
          Text(`设备 ID：${this.pairedDeviceId}`)
            .fontSize(13)
            .fontColor('#666666')
          Button('扫码更换 / 发送文件')
            .enabled(!this.isDownloading)
            .onClick(() => this.onOpenPair())
        }
        .width('100%')
        .padding(16)
        .backgroundColor('#FFFFFF')
        .borderRadius(12)
        .alignItems(HorizontalAlign.Start)

        Column({ space: 10 }) {
          Text('接收电脑分享（Windows → 鸿蒙）')
            .fontSize(15)
            .fontWeight(FontWeight.Medium)
          DownloadPanel({ deviceId: this.pairedDeviceId, blocked: false, working: $isDownloading })
        }
        .width('100%')
        .padding(16)
        .backgroundColor('#FFFFFF')
        .borderRadius(12)
        .alignItems(HorizontalAlign.Start)
      }
    }
    .width('100%')
    .padding(16)
    .alignItems(HorizontalAlign.Start)
  }
}

@Component
export struct DevicesTabView {
  @Prop hasPairing: boolean = false;
  @Prop pairedEndpoint: string = '';
  @Prop pairedDeviceId: string = '';
  onOpenRoute: (route: string) => void = () => {};

  build() {
    Column({ space: 12 }) {
      Column({ space: 10 }) {
        Text('连接电脑')
          .fontSize(16)
          .fontWeight(FontWeight.Medium)
        if (!this.hasPairing) {
          Row({ space: 8 }) {
            Text('尚未配对 Windows 电脑')
              .fontSize(14)
              .fontColor('#182431')
            Text('未配对')
              .fontSize(11)
              .fontColor('#666666')
              .backgroundColor('#E6E8EB')
              .padding({ left: 6, right: 6, top: 2, bottom: 2 })
              .borderRadius(4)
          }
          .width('100%')
          Text('在电脑端打开鸿窗互联点击「配对二维码」，使用手机扫码即可建立局域网安全连接。')
            .fontSize(13)
            .fontColor('#666666')
          Button('扫码配对电脑')
            .id('home-pair-upload')
            .width('100%')
            .onClick(() => this.onOpenRoute('PairAndUpload'))
        } else {
          Row({ space: 8 }) {
            Text('Windows 电脑')
              .fontSize(14)
              .fontColor('#182431')
            Text('已保存配对')
              .fontSize(11)
              .fontColor('#FFFFFF')
              .backgroundColor('#52C41A')
              .padding({ left: 6, right: 6, top: 2, bottom: 2 })
              .borderRadius(4)
          }
          .width('100%')
          Text('连接端点：' + this.pairedEndpoint)
            .fontSize(13)
            .fontColor('#666666')
          Text('设备 ID：' + this.pairedDeviceId)
            .fontSize(13)
            .fontColor('#666666')
          Row({ space: 8 }) {
            Button('配对与发送文件')
              .id('home-pair-rescan')
              .layoutWeight(1)
              .onClick(() => this.onOpenRoute('PairAndUpload'))
            Button('连接详情')
              .backgroundColor('#E6E8EB')
              .fontColor('#182431')
              .layoutWeight(1)
              .onClick(() => this.onOpenRoute('DeviceDetail'))
          }
          .width('100%')
        }
      }
      .width('100%')
      .padding(16)
      .backgroundColor('#FFFFFF')
      .borderRadius(12)
      .alignItems(HorizontalAlign.Start)

      Column({ space: 10 }) {
        Text('协同功能')
          .fontSize(16)
          .fontWeight(FontWeight.Medium)
        Row({ space: 8 }) {
          Button('接收电脑分享')
            .id('home-receive-share')
            .layoutWeight(1)
            .onClick(() => this.onOpenRoute('ReceiveShare'))
          Button('发送文件到电脑')
            .backgroundColor('#E6E8EB')
            .fontColor('#182431')
            .layoutWeight(1)
            .onClick(() => this.onOpenRoute('PairAndUpload'))
        }
        .width('100%')
        Row({ space: 8 }) {
          Button('文本与剪贴板发送')
            .id('open-send-confirm')
            .layoutWeight(1)
            .onClick(() => this.onOpenRoute('SendConfirm'))
          Button('共享手机屏幕')
            .id('open-screen-share')
            .backgroundColor('#E6E8EB')
            .fontColor('#182431')
            .layoutWeight(1)
            .onClick(() => this.onOpenRoute('ScreenShare'))
        }
        .width('100%')
      }
      .width('100%')
      .padding(16)
      .backgroundColor('#FFFFFF')
      .borderRadius(12)
      .alignItems(HorizontalAlign.Start)
    }
    .width('100%')
    .padding(16)
    .alignItems(HorizontalAlign.Start)
  }
}

@Component
export struct TransfersTabView {
  @Prop hasPairing: boolean = false;
  @Prop pairedEndpoint: string = '';
  onOpenRoute: (route: string) => void = () => {};

  build() {
    Column({ space: 12 }) {
      Column({ space: 10 }) {
        Text('接收电脑分享（Windows → 鸿蒙）')
          .fontSize(16)
          .fontWeight(FontWeight.Medium)
        Text(this.hasPairing ? '当前目标：' + this.pairedEndpoint : '当前未配对电脑')
          .fontSize(13)
          .fontColor('#666666')
        Text('查找电脑端已确认分享的文件，校验 SHA-256 后保存到手机目录。')
          .fontSize(13)
          .fontColor('#666666')
        Button('打开接收面板')
          .id('transfers-receive-share')
          .width('100%')
          .onClick(() => this.onOpenRoute('ReceiveShare'))
      }
      .width('100%')
      .padding(16)
      .backgroundColor('#FFFFFF')
      .borderRadius(12)
      .alignItems(HorizontalAlign.Start)

      Column({ space: 10 }) {
        Text('发送文件到电脑（鸿蒙 → Windows）')
          .fontSize(16)
          .fontWeight(FontWeight.Medium)
        Text('选择手机文件分块上传至电脑收件箱，支持中断后继续上传与整文件 SHA-256 校验。')
          .fontSize(13)
          .fontColor('#666666')
        Button('选择文件发送')
          .id('transfers-send-file')
          .width('100%')
          .onClick(() => this.onOpenRoute('PairAndUpload'))
      }
      .width('100%')
      .padding(16)
      .backgroundColor('#FFFFFF')
      .borderRadius(12)
      .alignItems(HorizontalAlign.Start)
    }
    .width('100%')
    .padding(16)
    .alignItems(HorizontalAlign.Start)
  }
}

@Component
export struct DeviceDetailView {
  @Prop hasPairing: boolean = false;
  @Prop pairedEndpoint: string = '';
  @Prop pairedDeviceId: string = '';
  onOpenRoute: (route: string) => void = () => {};

  build() {
    Column({ space: 12 }) {
      if (!this.hasPairing) {
        Column({ space: 10 }) {
          Text('尚未配对电脑')
            .fontSize(18)
            .fontWeight(FontWeight.Medium)
          Text('当前没有已保存的配对电脑。请在电脑端打开鸿窗互联生成配对二维码，然后使用手机扫码完成配对。')
            .fontSize(13)
            .fontColor('#666666')
          Button('去扫码配对')
            .width('100%')
            .onClick(() => this.onOpenRoute('PairAndUpload'))
        }
        .width('100%')
        .alignItems(HorizontalAlign.Start)
      } else {
        Column({ space: 10 }) {
          Text('Windows 电脑')
            .fontSize(18)
            .fontWeight(FontWeight.Medium)
          Text(`端点：${this.pairedEndpoint}`)
            .fontSize(13)
            .fontColor('#666666')
          Text(`设备 ID：${this.pairedDeviceId}`)
            .fontSize(13)
            .fontColor('#666666')
          Text('重新扫描新二维码将自动更新保存的连接凭证；电脑端停止会话后旧凭证自动失效。')
            .fontSize(13)
            .fontColor('#666666')
          Button('发送文件到电脑')
            .width('100%')
            .onClick(() => this.onOpenRoute('PairAndUpload'))
          Button('接收电脑分享')
            .width('100%')
            .backgroundColor('#E6E8EB')
            .fontColor('#182431')
            .onClick(() => this.onOpenRoute('ReceiveShare'))
          Button('更换配对二维码')
            .width('100%')
            .backgroundColor('#E6E8EB')
            .fontColor('#182431')
            .onClick(() => this.onOpenRoute('PairAndUpload'))
        }
        .width('100%')
        .alignItems(HorizontalAlign.Start)
      }
    }
    .width('100%')
    .padding(16)
    .alignItems(HorizontalAlign.Start)
  }
}
