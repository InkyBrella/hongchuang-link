import { BusinessError } from '@kit.BasicServicesKit';
import { picker } from '@kit.CoreFileKit';
import { DownloadOffer, findDownloadOffer, OfferChangedError } from './DownloadConnection';
import { clearDownload, DownloadControl, DownloadDraft, loadDownloadDraft, receiveDownload,
  saveDownloadDraft, saveDownloadedFile } from './DownloadTask';

const noSpaceLeftCode = 13900025;

function formatOfferBytes(bytes: number): string {
  if (bytes < 1024) {
    return `${bytes} 字节`;
  }
  if (bytes < 1024 * 1024) {
    return `${(bytes / 1024).toFixed(1)} KB（${bytes} 字节）`;
  }
  if (bytes < 1024 * 1024 * 1024) {
    return `${(bytes / (1024 * 1024)).toFixed(2)} MB（${bytes} 字节）`;
  }
  return `${(bytes / (1024 * 1024 * 1024)).toFixed(2)} GB（${bytes} 字节）`;
}

@Component
export struct DownloadPanel {
  @Prop @Watch('restoreDownload') deviceId: string = '';
  @Prop blocked: boolean = false;
  @Link working: boolean;
  @State private draft: DownloadDraft | undefined = undefined;
  @State private offer: DownloadOffer | undefined = undefined;
  @State private status: string = '';
  @State private savedBytes: number = 0;
  @State private verified: boolean = false;
  @State private loading: boolean = true;
  @State private downloading: boolean = false;
  @State private cancelling: boolean = false;
  private control: DownloadControl | undefined = undefined;

  aboutToAppear(): void {
    this.restoreDownload();
  }

  private async restoreDownload(): Promise<void> {
    this.reset();
    this.loading = true;
    const device = this.deviceId;
    try {
      const context = this.getUIContext().getHostContext();
      if (context !== undefined) {
        const draft = await loadDownloadDraft(context, device);
        if (this.deviceId === device && draft !== undefined) {
          this.draft = draft;
          this.offer = draft.offer;
          this.savedBytes = draft.offset;
          this.verified = draft.verified;
        }
      }
    } catch (_) {
      if (this.deviceId === device) {
        this.status = '暂时无法读取上次的下载任务。';
      }
    } finally {
      if (this.deviceId === device) {
        this.loading = false;
      }
    }
  }

  private reset(): void {
    this.draft = undefined;
    this.offer = undefined;
    this.status = '';
    this.savedBytes = 0;
    this.verified = false;
    this.cancelling = false;
  }

  private async findShare(): Promise<void> {
    if (this.blocked || this.working || this.loading || this.draft !== undefined) {
      return;
    }
    this.working = true;
    this.status = '正在查找 Windows 分享…';
    this.offer = undefined;
    try {
      this.offer = await findDownloadOffer(this.deviceId);
      this.status = this.offer === undefined ? 'Windows 暂无可下载的分享。' : '';
    } catch (error) {
      this.status = (error as Error).message || '暂时无法查找分享。';
    } finally {
      this.working = false;
    }
  }

  private async startDownload(): Promise<void> {
    const context = this.getUIContext().getHostContext();
    const offer = this.offer;
    if (context === undefined || this.blocked || this.working || offer === undefined || this.verified) {
      return;
    }
    this.working = true;
    this.downloading = true;
    this.status = '正在下载…';
    const control: DownloadControl = { cancelled: false };
    this.control = control;
    try {
      const draft: DownloadDraft = this.draft ?? { deviceId: this.deviceId, offer, offset: 0, verified: false };
      if (this.draft === undefined) {
        await saveDownloadDraft(context, draft);
        this.draft = draft;
      }
      await receiveDownload(context, draft, control, (offset: number) => { this.savedBytes = offset; });
      if (control.cancelled) {
        await clearDownload(context);
        this.reset();
        this.status = '已取消下载。';
      } else {
        this.verified = true;
        this.status = 'SHA-256 校验通过。请选择保存位置。';
      }
    } catch (error) {
      if (control.cancelled || error instanceof OfferChangedError) {
        try {
          await clearDownload(context);
          this.reset();
          this.status = control.cancelled ? '已取消下载。' : (error as Error).message;
        } catch (_) {
          this.status = '暂时无法清理下载任务，请重试取消。';
        }
      } else if ((error as BusinessError).code === noSpaceLeftCode) {
        this.status = '手机存储空间不足。释放空间后可继续下载。';
      } else {
        this.status = (error as Error).message || '下载中断，可继续下载。';
      }
    } finally {
      this.control = undefined;
      this.downloading = false;
      this.cancelling = false;
      this.working = false;
    }
  }

  private async cancelDownload(): Promise<void> {
    const context = this.getUIContext().getHostContext();
    if (this.control !== undefined) {
      if (this.control.cancelled || this.cancelling) {
        return;
      }
      this.control.cancelled = true;
      this.cancelling = true;
      this.status = '正在取消下载…';
      return;
    }
    if (this.blocked || this.working || context === undefined) {
      return;
    }
    this.working = true;
    try {
      if (this.draft !== undefined) {
        await clearDownload(context);
      }
      this.reset();
      this.status = '已取消下载。';
    } catch (_) {
      this.status = '暂时无法清理下载任务，请重试取消。';
    } finally {
      this.working = false;
    }
  }

  private async chooseDestination(): Promise<void> {
    const context = this.getUIContext().getHostContext();
    const draft = this.draft;
    if (context === undefined || draft === undefined || this.working || this.blocked || !this.verified) {
      return;
    }
    this.working = true;
    try {
      const options = new picker.DocumentSaveOptions();
      options.newFileNames = [draft.offer.fileName];
      const selected = await new picker.DocumentViewPicker(context).save(options);
      if (selected.length === 0) {
        return;
      }
      this.status = '正在保存已校验的文件…';
      await saveDownloadedFile(context, draft, selected[0]);
      await clearDownload(context);
      this.reset();
      this.status = '已保存文件。';
    } catch (error) {
      this.status = (error as BusinessError).code === noSpaceLeftCode
        ? '保存位置空间不足，请释放空间或选择其他位置。' : '保存未完成，请检查保存位置后重试。';
    } finally {
      this.working = false;
    }
  }

  private stateBadgeLabel(): string {
    if (this.verified) {
      return '校验通过 · 待保存';
    }
    if (this.downloading) {
      return this.cancelling ? '正在取消' : '正在下载';
    }
    if (this.draft !== undefined) {
      return '下载中断 · 可继续';
    }
    return '等待下载';
  }

  private progressPercent(size: number): number {
    if (size <= 0) {
      return this.verified ? 100 : 0;
    }
    return Math.min(100, Math.max(0, Math.floor((this.savedBytes * 100) / size)));
  }

  build() {
    Column({ space: 10 }) {
      if (this.offer === undefined) {
        Button('查找 Windows 分享')
          .id('download-find')
          .width('100%')
          .enabled(!this.working && !this.blocked && !this.loading)
          .onClick(() => { this.findShare(); })
      } else {
        Row({ space: 8 }) {
          Text(this.stateBadgeLabel())
            .fontSize(11)
            .fontColor('#0A59F7')
            .backgroundColor('#DCE8FF')
            .padding({ left: 8, right: 8, top: 3, bottom: 3 })
            .borderRadius(4)
          Blank()
          if (this.draft === undefined && !this.verified) {
            Button('重新查找')
              .id('download-refresh')
              .fontSize(12)
              .height(28)
              .backgroundColor('#E6E8EB')
              .fontColor('#182431')
              .enabled(!this.working && !this.blocked && !this.loading)
              .onClick(() => { this.findShare(); })
          }
        }
        .width('100%')

        Text(this.offer.fileName)
          .id('download-file-name')
          .fontSize(16)
          .fontWeight(FontWeight.Medium)
          .fontColor('#182431')

        Text(`文件大小：${formatOfferBytes(this.offer.size)}`)
          .id('download-file-size')
          .fontSize(13)
          .fontColor('#465367')

        if (this.draft !== undefined) {
          Progress({ value: this.progressPercent(this.offer.size), total: 100 })
            .width('100%')
          Text(`手机已保存 ${this.savedBytes} / ${this.offer.size} 字节（${this.progressPercent(this.offer.size)}%）`)
            .id('download-progress')
            .fontSize(13)
            .fontColor('#465367')
        }
        Row({ space: 12 }) {
          if (this.verified) {
            Button('选择保存位置')
              .id('download-save')
              .enabled(!this.working && !this.blocked)
              .onClick(() => { this.chooseDestination(); })
          } else {
            Button(this.draft === undefined ? '下载到手机' : '继续下载')
              .id('download-start')
              .enabled(!this.working && !this.blocked)
              .onClick(() => { this.startDownload(); })
          }
          Button(this.draft === undefined && !this.downloading ? '放弃此次分享' : '取消下载')
            .id('download-cancel')
            .backgroundColor('#E6E8EB')
            .fontColor('#182431')
            .enabled((this.downloading && !this.cancelling) || (!this.working && !this.blocked))
            .onClick(() => { this.cancelDownload(); })
        }
      }
      if (this.status.length > 0) {
        Text(this.status)
          .id('download-status')
          .fontSize(13)
          .fontColor('#182431')
      }
    }
    .width('100%')
    .alignItems(HorizontalAlign.Start)
  }
}
