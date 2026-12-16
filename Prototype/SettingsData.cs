using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Win32;

namespace Blink
{
    internal sealed partial class Panel
    {
        DateTime dailyDate;
        private void DailyBackup()
        {
            if (!Book.AutoBackup || dailyDate == DateTime.Today) return;
            dailyDate=DateTime.Today;
            var path=Path.Combine(store.BackupDirectory,"Blink-"+dailyDate.ToString("yyyyMMdd",CultureInfo.InvariantCulture)+".zip");
            // Keep compression off the input thread. Read an independent snapshot of the last atomic save.
            Task.Run(() => {
                try {
                    if (File.Exists(path)) return;
                    Directory.CreateDirectory(store.BackupDirectory);
                    var snapshot=new LocalStore(Path.GetDirectoryName(store.BackupDirectory));
                    var book=snapshot.Load();
                    if (!string.IsNullOrEmpty(snapshot.Warning)) throw new IOException(snapshot.Warning);
                    snapshot.Backup(book,path);
                }
                catch (Exception ex) {
                    Window.Dispatcher.BeginInvoke(new Action(()=>{
                        if (edgeDisposed) return;
                        dailyDate=default(DateTime);
                        Status("自动备份失败，"+ex.Message,true);
                    }));
                }
            });
        }

        private void DataSettings()
        {
            Switch("每日自动备份",Book.AutoBackup,b=>{
                dailyDate=default(DateTime);
                Book.AutoBackup=b;
                SavePreference();
            },"每天首次启动或保存时备份到本机");
            Setting("完整备份",ActionButton("保存 ZIP",()=>SaveCopy(true)),"包含草稿、回收站和图片，未加密");
            Setting("导出记录",ActionButton("导出",()=>SaveCopy(false)),"Markdown、TXT 或 JSON，不含回收站");
            Setting("从备份恢复",ActionButton("选择 ZIP",RestoreCopy),"恢复前会备份现有数据");
            Setting("本地数据",ActionButton("打开文件夹",()=> {
                try {
                    Directory.CreateDirectory(store.BackupDirectory);
                    Process.Start(new ProcessStartInfo(Path.GetDirectoryName(store.BackupDirectory)){UseShellExecute=true});
                }
                catch(Exception ex){Status(ex.Message,true);}
            }),"自动备份存放在 Backups 文件夹");
        }

        private bool ReadyForCopy()
        {
            if (editing!=null) {Status("请先保存或取消正在编辑的记录。",true);return false;}
            FinishStep(true);
            if (Save()) return true;
            Status("请先解决当前的保存错误。",true); return false;
        }
        private void SaveCopy(bool backup)
        {
            if (!ReadyForCopy()) return;
            var dialog=new SaveFileDialog {
                Title=backup?"备份闪记":"导出记录",
                FileName="Blink-"+DateTime.Now.ToString("yyyyMMdd-HHmmss",CultureInfo.InvariantCulture),
                Filter=backup?"闪记备份|*.zip":"Markdown|*.md|纯文本|*.txt|JSON|*.json",
                AddExtension=true, OverwritePrompt=true
            };
            try {
                if (dialog.ShowDialog(settingsWindow)!=true) return;
                if (backup) store.Backup(Book,dialog.FileName);
                else store.Export(Book,dialog.FileName);
                Status(backup?"备份已保存":"记录已导出");
            }
            catch(Exception ex) {DataError(ex);}
        }

        private void RestoreCopy()
        {
            if (!ReadyForCopy()) return;
            var dialog=new OpenFileDialog{Title="选择闪记备份", Filter="闪记备份|*.zip",CheckFileExists=true};
            try {
                if (dialog.ShowDialog(settingsWindow)!=true) return;
                if (MessageBox.Show(settingsWindow,"恢复将替换当前记录、回收站和草稿，保留本机设置。\n恢复前的副本会保存在数据目录的 Backups 文件夹。","从备份恢复",
                    MessageBoxButton.OKCancel,MessageBoxImage.Warning,MessageBoxResult.Cancel)!=MessageBoxResult.OK) return;
                RestoreData(dialog.FileName);
                Status("已恢复，原数据已备份");
            }
            catch(Exception ex) {DataError(ex);}
        }

        internal void RestoreData(string source)
        {
            Book=store.Restore(Book,source);
            dirty=false;
            draftTimer.Stop(); undoTimer.Stop(); messageAction=null; Show("Banner",false);
            expanded.Clear();
            if (calendarOpen) CalendarMode(false);
            SetEditor(null);
            OpenShelf(Shelf.Inbox);
        }

        private void DataError(Exception ex)
        {
            MessageBox.Show(settingsWindow,ex.GetBaseException().Message,"闪记数据操作失败",MessageBoxButton.OK,MessageBoxImage.Warning);
        }
    }
}
