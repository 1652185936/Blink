using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Blink
{
    internal sealed partial class Panel
    {
        private void BindDetailAttachments(Window owner, Entry draft, StackPanel host, TextBox title,
                                           TextBox body, Button attach, Action<string> status)
        {
            bool readOnly = draft.Archived || draft.DeletedUtc.HasValue;
            var created = new List<string>();

            DockPanel AttachmentLine(FrameworkElement content, string removeTag, string label, Action remove)
            {
                var row = new DockPanel { Margin=new Thickness(0,4,0,0) };
                if (!readOnly)
                {
                    var button = new Button { Tag=removeTag, Width=32, Height=32,
                        Content=MenuGlyph("M3,3 L13,13 M3,13 L13,3", MenuInk) };
                    AutomationProperties.SetName(button,label);
                    button.Click += (s,e) => { remove(); Render(); attach.Focus(); };
                    DockPanel.SetDock(button,Dock.Right);
                    row.Children.Add(button);
                }
                row.Children.Add(content);
                return row;
            }

            void Render()
            {
                host.Children.Clear();
                if (!string.IsNullOrEmpty(draft.Image))
                {
                    var panel = new DockPanel();
                    var photo = new Button { Tag="DetailPhoto", HorizontalAlignment=HorizontalAlignment.Left,
                        Margin=new Thickness(0,0,12,0), Padding=new Thickness(0) };
                    AutomationProperties.SetName(photo,"查看大图");
                    photo.Click += (s,e) => Preview(draft.Image,owner,status);
                    string path = store.ImagePath(draft.Image);
                    if (File.Exists(path))
                    {
                        var image = new Image { MaxWidth=170, Height=78, Stretch=Stretch.Uniform };
                        image.SizeChanged += (s,e) => image.Clip=new RectangleGeometry(new Rect(e.NewSize),6,6);
                        RenderOptions.SetBitmapScalingMode(image,BitmapScalingMode.HighQuality);
                        FileIcons.Load(image,path);
                        photo.Content=image;
                    }
                    else
                    {
                        photo.Content="图片已丢失";
                        photo.Foreground=WarningInk;
                    }
                    panel.Children.Add(photo);
                    if (draft.ImageOrigin!=null)
                    {
                        var origin = new NoteReference(draft.ImageOrigin,null);
                        var locate = new Button { Tag="DetailLocateImage", Content="打开位置", Foreground=Quiet,
                            FontSize=13, HorizontalAlignment=HorizontalAlignment.Left };
                        locate.Click += (s,e) => OpenReference(origin,status);
                        locate.ContextMenu=ReferenceMenu(new[]{origin},true,status);
                        panel.Children.Add(locate);
                    }
                    host.Children.Add(AttachmentLine(panel,"DetailRemoveImage","移除图片",
                        () => { draft.Image=null; draft.ImageOrigin=null; }));
                }
                foreach (var path in draft.Files ?? Array.Empty<string>())
                {
                    var target = new NoteReference(path,null);
                    var link = ReferenceButton(target,false,false,report:status);
                    host.Children.Add(AttachmentLine(link,"DetailRemoveFile","移除 "+target.Label,() => {
                        var remaining = draft.Files.Where(file => file!=path).ToArray();
                        draft.Files = remaining.Length==0 ? null : remaining;
                    }));
                }
                host.Visibility=host.Children.Count==0 ? Visibility.Collapsed : Visibility.Visible;
            }

            Render();
            if (readOnly) { attach.Visibility=Visibility.Collapsed; return; }

            void AddFiles(string[] files)
            {
                if (!files.All(ReferenceParser.IsDrivePath)) { status("请选择带盘符的本地文件。"); return; }
                draft.Files=AppendFiles(draft.Files,files);
                Render();
            }
            void AddPicture(BitmapSource picture,string origin)
            {
                try
                {
                    string name=StorePicture(picture);
                    created.Add(name);
                    draft.Image=name;
                    draft.ImageOrigin=origin;
                    Render();
                }
                catch (Exception ex) { status("无法保存图片。"+ex.Message); }
            }
            void PastePicture(BitmapSource picture,string origin)
            {
                if (!string.IsNullOrEmpty(draft.Image) && MessageBox.Show(owner,"替换当前图片？","添加图片",
                    MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes) return;
                AddPicture(picture,origin);
            }
            foreach (var editor in new[]{title,body})
                BindEditorPaste(editor,()=>string.IsNullOrEmpty(draft.Image),PastePicture,AddFiles,(text,retry)=>status(text));

            attach.Click += (s,e) => {
                var menu=NewMenu();
                AddChoice(menu,string.IsNullOrEmpty(draft.Image) ? "添加图片…" : "替换图片…",() => {
                    var file=new OpenFileDialog { Filter="图片|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff" };
                    if (file.ShowDialog(owner)!=true) return;
                    try { AddPicture(ReadBitmap(file.FileName),ReferenceParser.IsDrivePath(file.FileName) ? file.FileName : null); }
                    catch (Exception ex) { status("无法读取图片。"+ex.Message); }
                });
                AddChoice(menu,"添加文件…",() => {
                    var files=new OpenFileDialog { Filter="所有文件|*.*", Multiselect=true };
                    if (files.ShowDialog(owner)==true) AddFiles(files.FileNames);
                });
                OpenMenu(menu,attach,above:true);
            };

            // Never delete a pre-existing photo. Earlier notebook versions may still need it.
            owner.Closed += (s,e) => {
                foreach (string name in created)
                {
                    if (Book.DraftImage==name || Book.Items.Any(item=>item.Image==name)) continue;
                    try { File.Delete(store.ImagePath(name)); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            };
        }
    }
}
