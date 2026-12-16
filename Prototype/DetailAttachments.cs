using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace Blink
{
    internal sealed partial class Panel
    {
        private void BindDetailAttachments(Window owner, Entry draft, StackPanel host, TextBox title,
                                           TextBox body, Button attach, Action<string> status)
        {
            bool readOnly = draft.Archived || draft.DeletedUtc.HasValue;
            var created = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            DockPanel AttachmentLine(FrameworkElement content, string removeTag, string label, Action remove,
                                     NoteReference origin=null)
            {
                var row = new DockPanel { Margin=new Thickness(0,4,0,0) };
                var actions = new StackPanel { VerticalAlignment=VerticalAlignment.Center };
                if (!readOnly)
                {
                    var button = new Button { Tag=removeTag, Width=32, Height=32,
                        Content=MenuGlyph("M3,3 L13,13 M3,13 L13,3", MenuInk) };
                    AutomationProperties.SetName(button,label);
                    button.Click += (s,e) => { remove(); Render(); attach.Focus(); };
                    actions.Children.Add(button);
                }
                if (origin!=null)
                {
                    var locate = new Button { Tag="DetailLocateImage", Width=32, Height=32,
                        Content=MenuGlyph("M1,5 V4 Q1,2 3,2 H6 L8,4 H13 Q15,4 15,6 V12 Q15,14 13,14 H3 Q1,14 1,12 Z M1,6.5 H15", Quiet) };
                    AutomationProperties.SetName(locate,"打开图片位置，"+origin.Label);
                    locate.Click += (s,e) => OpenReference(origin,status);
                    locate.ContextMenu=ReferenceMenu(new[]{origin},true,status);
                    actions.Children.Add(locate);
                }
                DockPanel.SetDock(actions,Dock.Right);
                row.Children.Add(actions);
                row.Children.Add(content);
                return row;
            }

            DockPanel PhotoTile(PhotoRef picture, int index)
            {
                var origin=picture.Origin==null ? null : new NoteReference(picture.Origin,null);
                string label=origin?.Label ?? "第 "+(index+1)+" 张图片";
                var photo = new Button { Tag="DetailPhoto", Padding=new Thickness(0),
                    HorizontalAlignment=HorizontalAlignment.Left, Margin=new Thickness(0,0,3,0) };
                AutomationProperties.SetName(photo,"查看大图，"+label);
                photo.Click += (s,e) => Preview(picture.Name,owner,status);
                string path=store.ImagePath(picture.Name);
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
                var tile=AttachmentLine(photo,"DetailRemoveImage","移除 "+label,
                    () => draft.Photos=draft.Photos.Where((_,i)=>i!=index).ToArray(),origin);
                tile.Margin=new Thickness(0,4,11,4);
                return tile;
            }

            void Render()
            {
                host.Children.Clear();
                var pictures=draft.Photos;
                if (pictures.Length>0)
                {
                    var gallery=new WrapPanel();
                    for (int i=0; i<pictures.Length; i++) gallery.Children.Add(PhotoTile(pictures[i],i));
                    host.Children.Add(gallery);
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
                foreach (var remote in draft.RemoteFiles ?? Array.Empty<SyncFile>())
                    host.Children.Add(AttachmentLine(RemoteFileLabel(remote),"DetailRemoveRemote","移除 "+remote.Name,() => {
                        var remaining=draft.RemoteFiles.Where(file=>file!=remote).ToArray();
                        draft.RemoteFiles=remaining.Length==0 ? null : remaining;
                    }));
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
            void AddPhotos(PhotoRef[] photos)
            {
                created.UnionWith(photos.Select(p=>p.Name));
                draft.Photos=draft.Photos.Concat(photos).ToArray();
                Render();
            }
            void Report(string text,bool retry) => status(text);
            foreach (var editor in new[]{title,body})
                BindEditorPaste(editor,AddPhotos,AddFiles,Report);

            attach.Click += (s,e) => {
                var menu=NewMenu();
                AddChoice(menu,"添加图片…",() => {
                    var files=new OpenFileDialog { Filter="图片|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff", Multiselect=true };
                    if (files.ShowDialog(owner)==true) ImportPictureFiles(files.FileNames,AddPhotos,AddFiles,Report);
                });
                AddChoice(menu,"添加文件…",() => {
                    var files=new OpenFileDialog { Filter="所有文件|*.*", Multiselect=true };
                    if (files.ShowDialog(owner)==true) AddFiles(files.FileNames);
                });
                OpenMenu(menu,attach,above:true);
            };

            // Never delete a pre-existing photo. Earlier notebook versions may still need it.
            owner.Closed += (s,e) => {
                if (created.Count==0) return;
                created.ExceptWith(Book.DraftPhotos.Select(p=>p.Name));
                created.ExceptWith(Book.Items.SelectMany(item=>item.Photos).Select(p=>p.Name));
                foreach (string name in created)
                {
                    try { File.Delete(store.ImagePath(name)); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            };
        }
    }
}
