import { DeviceItem, DraftKind, NotificationSourceItem, PasteMockCase, SendDraft } from '../model/FrontendModels';

function pasteCaseLabel(c: PasteMockCase): string {
  switch (c) {
    case 'normalText':
      return '普通文本';
    case 'sampleLink':
      return '示例链接';
    case 'synthCode':
      return '合成验证码';
    case 'emptyBoard':
      return '空剪贴板';
    case 'nonText':
      return '非文本';
    case 'overLimit':
      return '超限文本';
    default:
      return '读取失败';
  }
}

@Component
export struct SendConfirmView {
  @Link draft: SendDraft;
  @Prop devices: DeviceItem[] = [];
  @Prop pasteCase: PasteMockCase = 'normalText';
  onSwitchPasteCase: (c: PasteMockCase) => void = () => {};
  onPasteSuccess: () => void = () => {};
  onPasteDeny: () => void = () => {};
  onSimulateShare: (kind: DraftKind) => void = () => {};
  onSendDraft: () => void = () => {};
  onClearDraft: () => void = () => {};

  private cases: PasteMockCase[] = ['normalText', 'sampleLink', 'synthCode', 'emptyBoard', 'nonText', 'overLimit', 'readFailed'];

  build() {
    Column({ space: 12 }) {
      Text('目标电脑').fontSize(14).fontColor('#666666').width('100%')
      if (this.devices.length === 0) {
        Text('尚未配对设备，请先完成配对。').fontSize(13).fontColor('#999999').width('100%')
      } else {
        Row({ space: 8 }) {
          ForEach(this.devices, (item: DeviceItem) => {
            Column({ space: 2 }) {
              Text(item.displayName).fontSize(13).fontColor(this.draft.targetDeviceId === item.id ? '#FFFFFF' : '#333333')
              Text(item.state === 'online' ? '在线' : '离线').fontSize(11).fontColor(this.draft.targetDeviceId === item.id ? '#FFFFFF' : '#999999')
            }
            .padding(8)
            .borderRadius(8)
            .backgroundColor(this.draft.targetDeviceId === item.id ? '#3A6FF7' : '#F2F3F5')
            .onClick(() => { this.draft.targetDeviceId = item.id; })
          }, (item: DeviceItem) => item.id)
        }
        .width('100%')
      }
      Text('粘贴用例（M0 模拟）').fontSize(14).fontColor('#666666').width('100%')
      Flex({ wrap: FlexWrap.Wrap }) {
        ForEach(this.cases, (c: PasteMockCase) => {
          Button(pasteCaseLabel(c))
            .fontSize(11)
            .height(30)
            .margin({ right: 6, bottom: 6 })
            .backgroundColor(this.pasteCase === c ? '#3A6FF7' : '#E8EAED')
            .fontColor(this.pasteCase === c ? '#FFFFFF' : '#333333')
            .onClick(() => { this.onSwitchPasteCase(c); })
        }, (c: PasteMockCase) => c)
      }
      .width('100%')
      Row({ space: 8 }) {
        Button('模拟分享链接').fontSize(12).height(32).onClick(() => { this.onSimulateShare('link'); })
        Button('模拟分享文件').fontSize(12).height(32).onClick(() => { this.onSimulateShare('file'); })
      }
      .width('100%')
      PasteButton({ icon: PasteIconStyle.LINES, text: PasteDescription.PASTE, buttonType: ButtonType.Capsule })
        .padding({ left: 16, right: 16, top: 10, bottom: 10 })
        .onClick((_event: ClickEvent, result: PasteButtonOnClickResult) => {
          if (result === PasteButtonOnClickResult.SUCCESS) {
            this.onPasteSuccess();
          } else {
            this.onPasteDeny();
          }
        })
      Column({ space: 6 }) {
        Text('来源：' + (this.draft.sourceLabel.length > 0 ? this.draft.sourceLabel : '未选择')).fontSize(12).fontColor('#999999').width('100%')
        Text('标题：' + (this.draft.title.length > 0 ? this.draft.title : '暂无草稿')).fontSize(13).fontColor('#333333').width('100%')
        if (this.draft.sizeText.length > 0) {
          Text('大小：' + this.draft.sizeText).fontSize(12).fontColor('#999999').width('100%')
        }
        TextArea({ text: this.draft.content })
          .fontSize(13)
          .height(90)
          .width('100%')
          .onChange((value: string) => { this.draft.content = value; })
        if (this.draft.statusMessage.length > 0) {
          Text(this.draft.statusMessage)
            .fontSize(12)
            .fontColor(this.draft.sendStatus === 'failed' ? '#E84026' : (this.draft.sendStatus === 'sent' ? '#1E8E3E' : '#0A59F7'))
            .width('100%')
        }
      }
      .width('100%')
      .padding(10)
      .borderRadius(8)
      .backgroundColor('#F7F8FA')
      Row({ space: 8 }) {
        Button('清空草稿').fontSize(13).layoutWeight(1).backgroundColor('#E8EAED').fontColor('#333333').onClick(() => { this.onClearDraft(); })
        Button('确认发送').id('send-confirm-submit').fontSize(13).layoutWeight(1).onClick(() => { this.onSendDraft(); })
      }
      .width('100%')
    }
    .width('100%')
    .padding(12)
  }
}

@Component
export struct SettingsPrivacyView {
  @Prop devices: DeviceItem[] = [];
  @Link notifications: NotificationSourceItem[];
  onUnpairDevice: (id: string) => void = () => {};
  onOpenDiagnostics: () => void = () => {};

  build() {
    Column({ space: 12 }) {
      Text('已配对设备').fontSize(14).fontColor('#666666').width('100%')
      if (this.devices.length === 0) {
        Text('暂无已配对设备。').fontSize(13).fontColor('#999999').width('100%')
      } else {
        ForEach(this.devices, (item: DeviceItem) => {
          Row() {
            Column({ space: 2 }) {
              Text(item.displayName).fontSize(14).fontColor('#333333')
              Text(item.address + ':' + item.port).fontSize(11).fontColor('#999999')
            }
            .alignItems(HorizontalAlign.Start)
            .layoutWeight(1)
            Button('解除配对')
              .fontSize(12)
              .height(30)
              .backgroundColor('#FDE8E4')
              .fontColor('#E84026')
              .onClick(() => { this.onUnpairDevice(item.id); })
          }
          .width('100%')
          .padding({ top: 6, bottom: 6 })
        }, (item: DeviceItem) => item.id)
      }
      Text('通知偏好').fontSize(14).fontColor('#666666').width('100%')
      ForEach(this.notifications, (item: NotificationSourceItem) => {
        Row() {
          Column({ space: 2 }) {
            Text(item.title).fontSize(14).fontColor('#333333')
            Text(item.subtitle).fontSize(11).fontColor('#999999')
          }
          .alignItems(HorizontalAlign.Start)
          .layoutWeight(1)
          Text(item.stateLabel).fontSize(11).fontColor('#999999').margin({ right: 8 })
          Toggle({ type: ToggleType.Switch, isOn: item.enabled })
            .enabled(item.canToggle)
            .onChange((isOn: boolean) => {
              item.enabled = isOn;
              item.stateLabel = isOn ? '已开启' : '已关闭';
            })
        }
        .width('100%')
        .padding({ top: 6, bottom: 6 })
      }, (item: NotificationSourceItem) => item.id)
      Text('隐私说明').fontSize(14).fontColor('#666666').width('100%')
      Text('本应用仅在局域网内传输数据，剪贴板读取需你主动点击粘贴按钮触发；不收集、不上传任何内容。')
        .fontSize(12)
        .fontColor('#999999')
        .width('100%')
      Button('打开开发诊断（HTTPS/WSS 探针）')
        .id('settings-open-diagnostics')
        .fontSize(13)
        .width('100%')
        .backgroundColor('#E8EAED')
        .fontColor('#333333')
        .onClick(() => { this.onOpenDiagnostics(); })
    }
    .width('100%')
    .padding(12)
  }
}
