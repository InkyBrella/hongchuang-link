import { DeviceItem, TransferItem } from '../model/FrontendModels';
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
  @Prop devices: DeviceItem[] = [];
  @Prop hasPairing: boolean = false;
  @Prop pairedEndpoint: string = '';
  onOpenRoute: (route: string) => void = () => {};

  build() {
    Column({ space: 12 }) {
      Column({ space: 10 }) {
        Text('电脑直连与文件收发')
          .fontSize(16)
          .fontWeight(FontWeight.Medium)
        if (!this.hasPairing) {
          Text('未配对电脑：扫码配对后可双向收发文件')
            .fontSize(13)
            .fontColor('#666666')
        } else {
          Text(`已配对 Windows：${this.pairedEndpoint}`)
            .fontSize(13)
            .fontColor('#666666')
        }
        Row({ space: 8 }) {
          Button('接收电脑分享')
            .id('home-receive-share')
            .onClick(() => this.onOpenRoute('ReceiveShare'))
          Button('配对与发送文件')
            .id('home-pair-upload')
            .onClick(() => this.onOpenRoute('PairAndUpload'))
        }
      }
      .width('100%')
      .padding(16)
      .backgroundColor('#FFFFFF')
      .borderRadius(12)
      .alignItems(HorizontalAlign.Start)

      if (this.devices.length === 0) {
        Column({ space: 12 }) {
          Text('尚未连接任何电脑').fontSize(16).fontColor('#666666')
          Text('扫描配对码或等待发现设备').fontSize(13).fontColor('#999999')
          Button('扫码配对').id('home-scan-pair').onClick(() => this.onOpenRoute('ScanConfirm'))
        }.width('100%').padding(24)
      } else {
        ForEach(this.devices, (item: DeviceItem) => {
          this.DeviceCard(item)
        }, (item: DeviceItem) => item.id)
        Button('扫码配对').id('home-scan-pair-more').onClick(() => this.onOpenRoute('ScanConfirm'))
      }
    }.width('100%').padding(16).alignItems(HorizontalAlign.Start)
  }

  @Builder
  DeviceCard(item: DeviceItem) {
    Column({ space: 8 }) {
      Row({ space: 8 }) {
        Text(item.displayName).fontSize(16).fontWeight(FontWeight.Medium)
        Text(item.state === 'online' ? '在线' : '离线')
          .fontSize(11).fontColor(Color.White)
          .backgroundColor(item.state === 'online' ? '#52C41A' : '#999999')
          .padding({ left: 6, right: 6, top: 2, bottom: 2 }).borderRadius(4)
      }.width('100%')
      Text(`${item.address}:${item.port}`).fontSize(12).fontColor('#666666')
      Text(`最近在线：${item.lastSeen}`).fontSize(12).fontColor('#999999')
      if (item.state !== 'online' && item.failureMessage.length > 0) {
        Text(item.failureMessage).fontSize(12).fontColor('#D93026')
        Row({ space: 8 }) {
          Button('重新连接').fontSize(12).onClick(() => this.onOpenRoute('DeviceDetail'))
          Button('更新地址').fontSize(12).onClick(() => this.onOpenRoute('DeviceDetail'))
        }
      }
      Row({ space: 8 }) {
        Button('设备详情').fontSize(12).onClick(() => this.onOpenRoute('DeviceDetail'))
        Button('发送内容').id('open-send-confirm').fontSize(12).onClick(() => this.onOpenRoute('SendConfirm'))
        Button('共享屏幕').id('open-screen-share').fontSize(12).onClick(() => this.onOpenRoute('ScreenShare'))
      }
    }.width('100%').padding(16).backgroundColor('#FFFFFF').borderRadius(12).alignItems(HorizontalAlign.Start)
  }
}

@Component
export struct TransfersTabView {
  @Prop transfers: TransferItem[] = [];
  @Prop hasPairing: boolean = false;
  @Prop pairedEndpoint: string = '';
  onAction: (id: string, act: string) => void = () => {};
  onOpenRoute: (route: string) => void = () => {};

  build() {
    Column({ space: 12 }) {
      Column({ space: 10 }) {
        Text('实际文件互传入口')
          .fontSize(16)
          .fontWeight(FontWeight.Medium)
        if (!this.hasPairing) {
          Text('未配对电脑：扫码配对后可双向收发文件')
            .fontSize(13)
            .fontColor('#666666')
        } else {
          Text(`已配对 Windows：${this.pairedEndpoint}`)
            .fontSize(13)
            .fontColor('#666666')
        }
        Row({ space: 8 }) {
          Button('接收电脑分享')
            .id('transfers-receive-share')
            .onClick(() => this.onOpenRoute('ReceiveShare'))
          Button('发送文件到电脑')
            .id('transfers-send-file')
            .onClick(() => this.onOpenRoute('PairAndUpload'))
        }
      }
      .width('100%')
      .padding(16)
      .backgroundColor('#FFFFFF')
      .borderRadius(12)
      .alignItems(HorizontalAlign.Start)

      Text('进行中').fontSize(14).fontWeight(FontWeight.Medium).width('100%')
      if (this.transfers.filter((t: TransferItem) => t.status !== 'completed').length === 0) {
        Text('暂无进行中的传输').fontSize(12).fontColor('#999999').width('100%')
      }
      ForEach(this.transfers.filter((t: TransferItem) => t.status !== 'completed'), (item: TransferItem) => {
        this.TransferCard(item, false)
      }, (item: TransferItem) => item.id)
      Text('已完成').fontSize(14).fontWeight(FontWeight.Medium).width('100%')
      if (this.transfers.filter((t: TransferItem) => t.status === 'completed').length === 0) {
        Text('暂无已完成的传输').fontSize(12).fontColor('#999999').width('100%')
      }
      ForEach(this.transfers.filter((t: TransferItem) => t.status === 'completed'), (item: TransferItem) => {
        this.TransferCard(item, true)
      }, (item: TransferItem) => item.id)
    }.width('100%').padding(16).alignItems(HorizontalAlign.Start)
  }

  @Builder
  TransferCard(item: TransferItem, done: boolean) {
    Column({ space: 6 }) {
      Row({ space: 6 }) {
        Text(item.isSend ? '发送' : '接收').fontSize(11).fontColor('#1A73E8')
        Text(item.fileName).fontSize(14).maxLines(1)
          .textOverflow({ overflow: TextOverflow.Ellipsis }).layoutWeight(1)
        Text(item.sizeText).fontSize(11).fontColor('#999999')
      }.width('100%')
      Progress({ value: item.progress, total: 100 }).width('100%')
      Text(item.speedText).fontSize(11).fontColor('#999999')
      if (item.errorHint.length > 0) {
        Text(item.errorHint).fontSize(11).fontColor('#D93026')
      }
      Row({ space: 8 }) {
        if (!done && item.status !== 'failed' && item.status !== 'canceled') {
          Button('取消').fontSize(11).height(28).onClick(() => this.onAction(item.id, 'cancel'))
        }
        if (item.status === 'failed') {
          Button('重试').fontSize(11).height(28).onClick(() => this.onAction(item.id, 'retry'))
        }
      }
    }.width('100%').padding(12).backgroundColor('#FFFFFF').borderRadius(12).alignItems(HorizontalAlign.Start)
  }
}

@Component
export struct DeviceDetailView {
  @Prop device: DeviceItem;
  onOpenRoute: (route: string) => void = () => {};
  onUnpair: () => void = () => {};

  build() {
    Column({ space: 12 }) {
      Text(this.device.displayName).fontSize(18).fontWeight(FontWeight.Medium).width('100%')
      Row({ space: 8 }) {
        Text('连接状态').fontSize(12).fontColor('#666666')
        Text(this.device.state === 'online' ? '在线' : '离线')
          .fontSize(12).fontColor(this.device.state === 'online' ? '#52C41A' : '#D93026')
      }.width('100%')
      Text(`地址：${this.device.address}:${this.device.port}`).fontSize(12).fontColor('#666666').width('100%')
      Text(`最近在线：${this.device.lastSeen}`).fontSize(12).fontColor('#999999').width('100%')
      if (this.device.state !== 'online') {
        Text('电脑离线时无法发送或投屏，请重新连接后再试。').fontSize(12).fontColor('#D93026').width('100%')
      }
      Button('发送文件/文本').width('100%').onClick(() => this.onOpenRoute('SendConfirm'))
      Button('接收电脑分享').width('100%').onClick(() => this.onOpenRoute('ReceiveShare'))
      Button('发起投屏').width('100%').onClick(() => this.onOpenRoute('ScreenShare'))
      Button('解除配对').width('100%').backgroundColor('#D93026').onClick(() => this.onUnpair())
    }.width('100%').padding(16).alignItems(HorizontalAlign.Start)
  }
}
