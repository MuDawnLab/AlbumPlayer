// Makes records of the old app (LoveMyShelf) with the old app's own code, for the checks of bringing them over: built
// together with LoveMyShelf\src (which is only read), run on folders of the check's own. C# 5 (the .NET Framework's compiler).
//   OldMaker make <data> <media>     the records of every kind there is, about made-up files in <media> (expect.txt: what was made)
//   OldMaker many <data> <media> <n> n covers of made-up pictures
//   OldMaker light <out.txt>         what the old app's brightness and color rules make of made-up colors
//   OldMaker faces <list> <out>      the old app's own face numbers of pictures (the two models in faces and onnxruntime.dll in upscale\ beside this program)
//   OldMaker groups <in> <out>       how the old app groups faces (the numbers made up by the check)
//   OldMaker names <data> <in>       writes faces.txt beside records of <data>, the old app's way
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;

namespace LoveMyShelf {
    static class OldMaker {
        static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
        static readonly StringBuilder expect=new StringBuilder();
        static GalleryStore store;
        static string covers;

        [STAThread]
        static int Main(string[] args) {
            try {
                if(args[0]=="light"){Colors(args[1]);return 0;}
                if(args[0]=="faces")return FaceEngine.RunChild(args[1],args[2]);
                if(args[0]=="groups"){Groups(args[1],args[2]);return 0;}
                if(args[0]=="names"){Names(args[1],args[2]);return 0;}
                string data=Path.GetFullPath(args[1]),media=Path.GetFullPath(args[2]);
                if(data.IndexOf("AlbumPlayer.Checks",StringComparison.OrdinalIgnoreCase)<0)throw new InvalidOperationException("only a check's own folder");
                ErrorLog.FolderForChecks=data;
                Directory.CreateDirectory(data);
                store=new GalleryStore(Path.Combine(data,"Folders"));
                covers=Path.Combine(media,"표지 모음");
                Directory.CreateDirectory(covers);
                if(args[0]=="many")Many(media,Int32.Parse(args[3]));else Make(data,media);
                File.WriteAllText(Path.Combine(data,"expect.txt"),expect.ToString(),new UTF8Encoding(false));
                return 0;
            } catch(Exception ex) {Console.Error.WriteLine(ex);return 1;}
        }

        static Photo Of(Album album,string name) {
            int skipped;
            return store.Photos(album,out skipped).First(p=>p.Name==name && !p.IsExtra);
        }
        static BitmapSource PreviewOf(string path,int frame,double? ms) {
            return AnimationFrames.Supports(path)?AnimationFrames.SavedFrame(path,new Photo {FrameIndex=frame,FrameTime=ms},2200,CancellationToken.None):Pictures.Load(path,2200);
        }
        // A cover the way the old app's window saves one.
        static Photo Cover(string key,Album album,string name,Rect crop,double rotation=0,double? ms=null,int frame=0,AdjustValues adjust=default(AdjustValues),
            CoverPlace place=CoverPlace.CoverFolder,string picture=null,string drawings=null,bool old=false,bool extra=false) {
            var photo=Of(album,name);
            string original=photo.Original;
            if(extra)photo=GalleryStore.NewCoverRecord(photo,original);
            var preview=picture!=null?Pictures.Load(picture,2200):PreviewOf(original,frame,ms);
            var made=store.Reframe(photo,preview,crop,frame,rotation,ms,0,old?CoverOutputMode.SavedImage:CoverOutputMode.Native,old?1920:0,CancellationToken.None,
                old?null:covers,adjust.Brightness,place,picture,drawings,adjust);
            Say(key,made);
            return made;
        }
        static void Say(string key,Photo p) {
            expect.Append(key).Append('\t').Append(p.Folder).Append('\t').Append(Path.GetFileName(p.Thumb)).Append('\t').Append(p.ActiveCoverFile??"").Append('\t').Append(p.MotionFile??"").Append('\n');
        }
        static Rect R(double x,double y,double w,double h){return new Rect(x,y,w,h);}

        static void Make(string data,string media) {
            string trip=Path.Combine(media,"여행"),inner=Path.Combine(trip,"안쪽"),hidden=Path.Combine(media,"숨긴 폴더"),other=Path.Combine(media,"다른 하드"),second=Path.Combine(media,"둘째");
            var b=store.OpenFolder(second);
            var a=store.OpenFolder(trip);
            var h=store.OpenFolder(hidden);
            var o=store.OpenFolder(other);
            store.HideFolder(h);
            store.MoveTab(a,0);
            var i=store.OpenSubfolder(inner);
            new XElement("options",new XAttribute("tileShape","1:1"),new XAttribute("language","ko"),new XAttribute("coverDirectory",covers)).Save(Path.Combine(store.Root,"options.xml"));

            // A photo with three covers of different shapes, one turned and adjusted, one hidden; then arranged by hand.
            Cover("tall",a,"photo.jpg",R(0.3,0,0.421875,1));
            var look=new AdjustValues {Brightness=Light.Encode(40,Light.Soft),Contrast=10,Saturation=-20,Temperature=15,Sharpness=30};
            var turned=Cover("turned",a,"photo.jpg",R(0.25,0.2,0.45,0.8),7.5,null,0,look,CoverPlace.CoverFolder,null,null,false,true);
            var away=Cover("hidden",a,"photo.jpg",R(0.1,0.1,0.375,0.5),0,null,0,default(AdjustValues),CoverPlace.CoverFolder,null,null,false,true);
            store.SetCollectionExcluded(away,true);
            GalleryStore.ArrangeCover(turned,Int32.MinValue);
            // A frame that reaches past the picture at both sides (black columns in the file), beside the original.
            Cover("columns",a,"tall.jpg",R(-0.5,0.25,2,0.5),0,null,0,default(AdjustValues),CoverPlace.BesideOriginal);
            // Past the top and the bottom (rows the file is saved without), in the subfolder, seen in the dark.
            Cover("rows",a,"video.mp4",R(0.35,-0.5,0.3,2),0,1500,0,new AdjustValues {Brightness=Light.Encode(60,Light.Dark)},CoverPlace.Subfolder);
            Cover("second",a,"video.mp4",R(0.2,0,0.31640625,1),0,9000,0,new AdjustValues {Brightness=Light.Encode(-30,Light.Sheet)},CoverPlace.CoverFolder,null,null,false,true);
            Cover("whole",a,"video.mp4",R(0,0,1,1),0,5000,0,default(AdjustValues),CoverPlace.CoverFolder,null,null,false,true);
            // A quarter turn.
            Cover("quarter",a,"side.mp4",R(0.1,-0.2,0.5,1.4),90,3000,0,default(AdjustValues));
            // A GIF's picture by its number, and GIF covers of three kinds.
            var gif=Cover("gif",i,"moving.gif",R(0.1,0.1,0.6,0.8),0,null,5);
            Motion("gif",gif,Path.Combine(media,"made.gif"),".gif",1,2);
            var v1=Cover("webp",i,"clip.mp4",R(0.3,0,0.31640625,1),0,2000);
            Motion("webp",v1,Path.Combine(media,"made.webp"),".webp",0.5,1.5);
            var v2=Cover("mp4",i,"clip.mp4",R(0.1,0,0.5625,1),0,6000,0,default(AdjustValues),CoverPlace.CoverFolder,null,null,false,true);
            Motion("mp4",v2,Path.Combine(media,"made.mp4"),".mp4",1,1);
            // A picture made outside.
            Cover("outside",b,"film.mp4",R(0.1,0.05,0.5,0.8),0,null,0,default(AdjustValues),CoverPlace.CoverFolder,Path.Combine(media,"outside.png"));
            Cover("film",b,"film.mp4",R(0.2,0,0.31640625,1),0,4000,0,default(AdjustValues),CoverPlace.CoverFolder,null,null,false,true);
            // Upscaled, and the upscaled one chosen.
            var up=Cover("upscaled",b,"small.jpg",R(0.2,0.1,0.5,0.8));
            string big=Path.Combine(data,"big.tmp");
            Enlarge(up.CoverFile,big,3);
            up=GalleryStore.AttachUpscale(up,Path.GetFileName(up.Thumb),big);
            up=GalleryStore.ChooseUpscale(up,true);
            Say("upscaled-file",up);
            // Drawn on.
            Cover("drawn",b,"drawn.mp4",R(0.2,0,0.4,1),0,7000,0,default(AdjustValues),CoverPlace.CoverFolder,null,"v1|b,FF0000,8,1,0.1,0.1,0.5,0.4");
            // Made the way old versions did: no file of its own, only a picture in the record.
            Cover("oldstyle",b,"oldstyle.jpg",R(0.2,0.1,0.3,0.8),0,null,0,default(AdjustValues),CoverPlace.CoverFolder,null,null,true);
            // In a folder that is not in the list.
            Cover("unlisted",h,"hidden.jpg",R(0.2,0,0.421875,1));
            // Its drive is another one now (the number written down is not this drive's).
            Cover("elsewhere",o,"other.jpg",R(0.2,0,0.421875,1));
            // What will be gone, renamed, moved, damaged.
            Cover("gone",b,"gone.jpg",R(0.2,0,0.421875,1));
            Cover("renamed",b,"renamed.jpg",R(0.3,0,0.421875,1));
            Cover("moved",b,"moved.jpg",R(0.35,0,0.421875,1));
            var bad=Cover("damaged",b,"damaged.jpg",R(0.2,0,0.421875,1));
            var lost=Cover("nofile",b,"nofile.jpg",R(0.2,0,0.421875,1));
            // Versions before kept a small picture in the record as well: one whose file is gone, one whose file is on a drive that is not here.
            var kept1=Cover("smallkept",b,"smallkept.jpg",R(0.2,0,0.421875,1));
            var kept2=Cover("smallaway",b,"smallaway.jpg",R(0.1,0.1,0.375,0.5));
            foreach(var k in new[]{kept1,kept2})Pictures.Thumbnail(Pictures.Load(k.Original,2200),k.Crop,k.Thumb);
            var kept=Cover("existing",b,"existing.mp4",R(0.1,0,0.31640625,1),0,8000);
            Cover("existing2",b,"existing.mp4",R(0.4,0,0.31640625,1),0,1000,0,default(AdjustValues),CoverPlace.CoverFolder,null,null,false,true);

            Tags.Change(new[]{Of(a,"photo.jpg"),Of(a,"video.mp4")},new[]{"여행","강아지 산책"},null);
            Tags.Change(new[]{Of(b,"only tag.jpg")},new[]{"태그만"},null);
            Tags.Change(new[]{Of(b,"tag renamed.jpg")},new[]{"이름 바뀐 것"},null);
            Tags.Change(new[]{Of(b,"renamed.jpg")},new[]{"여행"},null);

            // The drives' numbers, as the old app notes them beside each folder (only this drive is looked at).
            var drives=new DriveLayout();
            string root=Path.GetPathRoot(media);
            drives.Add(root,OriginalLocator.VolumeOf(root));
            DriveLinks.Run(store,drives,CancellationToken.None);

            // What happened since, outside the program.
            File.Delete(Path.Combine(second,"gone.jpg"));
            File.Move(Path.Combine(second,"renamed.jpg"),Path.Combine(second,"새 이름.jpg"));
            Directory.CreateDirectory(Path.Combine(second,"옮긴 곳"));
            File.Move(Path.Combine(second,"moved.jpg"),Path.Combine(second,"옮긴 곳","moved.jpg"));
            File.Move(Path.Combine(second,"tag renamed.jpg"),Path.Combine(second,"태그 새 이름.jpg"));
            File.WriteAllText(Path.Combine(bad.Folder,"photo.xml"),"<photo name=\"damaged.jpg\" x=");
            File.Delete(lost.CoverFile);
            File.Delete(kept1.CoverFile);
            var awayXml=XElement.Load(Path.Combine(kept2.Folder,"photo.xml"));
            expect.Append("smallaway-real\t").Append(kept2.Folder).Append('\t').Append(Path.GetFileName(kept2.Thumb)).Append('\t').Append(kept2.CoverFile).Append("\t\n");
            awayXml.SetAttributeValue("coverFile",@"?:\없는 곳\"+Path.GetFileName(kept2.CoverFile));
            awayXml.Save(Path.Combine(kept2.Folder,"photo.xml"));
            // The letter of "다른 하드" is another drive's now: the numbers noted are of one that is not here.
            File.WriteAllText(Path.Combine(o.Folder,"volume.txt"),"305419896");
            foreach(string record in Directory.GetDirectories(o.Folder,"p-*")) {
                string origin=Path.Combine(record,"origin.xml");
                var x=XElement.Load(origin);x.SetAttributeValue("volume","305419896");x.Save(origin);
            }
            // An edited copy beside its original, as [Save as new file] of the old app made it.
            L.Korean=true;
            SharedCoverFiles.WriteEditedJpg(Path.Combine(trip,"photo.jpg"),Pictures.Load(Path.Combine(trip,"photo.jpg")),R(0.1,0.1,0.5,0.5),0,default(AdjustValues),null,null,CancellationToken.None);
        }

        static void Motion(string key,Photo photo,string file,string ending,double before,double after) {
            string part=Path.Combine(covers,"."+Guid.NewGuid().ToString("N")+".tmp");
            File.Copy(file,part);
            string made=SharedCoverFiles.Publish(part,covers,SharedCoverFiles.Stem(photo.Name,photo.Folder,Path.GetFileName(photo.Thumb)+ending,false),CancellationToken.None,ending);
            var linked=GalleryStore.AttachMotion(photo,made,new MotionRequest {Before=before,After=after,Format=ending.Substring(1)});
            Say(key+"-motion",linked);
        }
        static void Enlarge(string from,string to,int times) {
            var source=Pictures.Load(from);
            var big=new TransformedBitmap(source,new ScaleTransform(times,times));
            var encoder=new JpegBitmapEncoder {QualityLevel=95};
            encoder.Frames.Add(BitmapFrame.Create(big));
            using(var stream=File.Create(to))encoder.Save(stream);
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode)]
        static extern bool CreateHardLink(string link,string file,IntPtr none);

        // Many covers, quickly: real ones of a few pictures, their records written again and again under other names.
        static void Many(string media,int count) {
            string folder=Path.Combine(media,"많은 사진");
            var album=store.OpenFolder(folder);
            new XElement("options",new XAttribute("tileShape","3:4"),new XAttribute("coverDirectory",covers)).Save(Path.Combine(store.Root,"options.xml"));
            int skipped;
            var photos=store.Photos(album,out skipped);
            var models=new List<Photo>();
            foreach(var photo in photos.Take(8)) {
                var preview=PreviewOf(photo.Original,0,AnimationFrames.Supports(photo.Original)?(double?)2000:null);
                models.Add(store.Reframe(photo,preview,R(0.2,0,0.421875,1),0,0,AnimationFrames.Supports(photo.Original)?(double?)2000:null,0,CoverOutputMode.Native,0,CancellationToken.None,covers));
            }
            for(int n=models.Count;n<count;n++) {
                var photo=photos[n%photos.Count];
                var model=models[n%models.Count];
                string basis=Path.Combine(album.Folder,"p-"+GalleryStore.KeyOf(photo.Name));
                string record=Directory.Exists(basis)?basis+"-"+Guid.NewGuid().ToString("N").Substring(0,10):basis;
                Directory.CreateDirectory(record);
                string thumb="grid-"+Guid.NewGuid().ToString("N")+".jpg";
                // (One file under many names: thousands of covers of a real size would fill the drive.)
                string cover=Path.Combine(covers,SharedCoverFiles.Stem(photo.Name,record,thumb,false)+".jpg");
                if(!CreateHardLink(cover,model.CoverFile,IntPtr.Zero))throw new IOException("no link");
                var xml=XElement.Load(Path.Combine(model.Folder,"photo.xml"));
                xml.SetAttributeValue("name",photo.Name);xml.SetAttributeValue("original",photo.Name);xml.SetAttributeValue("thumb",thumb);
                xml.SetAttributeValue("coverFile",cover);xml.SetAttributeValue("coverCreated",DateTime.UtcNow.Ticks+n);
                if(xml.Attribute("frameTimeMs")!=null)xml.SetAttributeValue("frameTimeMs",(n%17)*1000+500);
                xml.Save(Path.Combine(record,"photo.xml"));
                OriginalLocator.Remember(GalleryStore.Read(record,photo.Original),photo.Original);
            }
        }

        // "threshold", then a face a line: name TAB people it is not (with | between) TAB its 128 numbers (base64). Out: a line for each
        // group: name or "-", its faces, and those offered to it (by their numbers in the list); then "singles". One at a time, so the
        // same file can hold several questions ("=" between them).
        static void Groups(string list,string output) {
            var text=new StringBuilder();
            var faces=new List<Face>();double threshold=0;
            Action ask=()=>{
                var number=new Dictionary<Face,int>();
                for(int i=0;i<faces.Count;i++)number[faces[i]]=i;
                List<Face> singles;
                var clock=System.Diagnostics.Stopwatch.StartNew();
                var groups=FaceGroups.Build(faces,threshold,out singles);
                text.Append("time ").Append(clock.Elapsed.TotalMilliseconds.ToString("R",Inv)).Append('\n');
                foreach(var g in groups)text.Append(g.Name??"-").Append('\t').Append(String.Join(" ",g.Faces.Select(f=>number[f].ToString(Inv)))).Append('\t').Append(String.Join(" ",g.New.Select(f=>number[f].ToString(Inv)))).Append('\n');
                text.Append("singles\t").Append(String.Join(" ",singles.Select(f=>number[f].ToString(Inv)))).Append("\t\n=\n");
                faces.Clear();
            };
            bool first=true;
            foreach(string line in File.ReadLines(list,Encoding.UTF8)) {
                if(line=="="){ask();first=true;continue;}
                if(first){threshold=Double.Parse(line,Inv);first=false;continue;}
                var p=line.Split('\t');
                var face=new Face {Name=p[0],Not=p[1].Split(new[]{'|'},StringSplitOptions.RemoveEmptyEntries).ToList(),Vector=new float[128]};
                var bytes=Convert.FromBase64String(p[2]);
                Buffer.BlockCopy(bytes,0,face.Vector,0,bytes.Length);
                faces.Add(face);
            }
            if(faces.Count>0)ask();
            File.WriteAllText(output,text.ToString(),new UTF8Encoding(false));
        }
        // A face a line: the record's folder TAB x y w h score TAB name TAB people it is not TAB its 128 numbers (base64). The original
        // of a face with a name gets its tag too, as the old app's window does.
        static void Names(string data,string list) {
            if(data.IndexOf("AlbumPlayer.Checks",StringComparison.OrdinalIgnoreCase)<0)throw new InvalidOperationException("only a check's own folder");
            ErrorLog.FolderForChecks=data;
            store=new GalleryStore(Path.Combine(data,"Folders"));
            foreach(var record in File.ReadLines(list,Encoding.UTF8).Select(l=>l.Split('\t')).GroupBy(p=>p[0])) {
                int skipped;
                var cover=store.SavedCovers(out skipped).First(c=>String.Equals(c.Folder,record.Key,StringComparison.OrdinalIgnoreCase));
                var faces=new List<Face>();
                foreach(var p in record) {
                    var n=p[1].Split(' ').Select(v=>Double.Parse(v,Inv)).ToArray();
                    var face=new Face {Cover=cover,X=n[0],Y=n[1],W=n[2],H=n[3],Score=(float)n[4],Name=p[2],Not=p[3].Split(new[]{'|'},StringSplitOptions.RemoveEmptyEntries).ToList(),Vector=new float[128]};
                    var bytes=Convert.FromBase64String(p[4]);
                    Buffer.BlockCopy(bytes,0,face.Vector,0,bytes.Length);
                    faces.Add(face);
                }
                FaceFiles.Write(cover,faces);
                foreach(var face in faces)if(face.Name.Length>0)Tags.Change(new[]{cover},new[]{face.Name},null);
            }
        }

        // Colors through the old app's own rules: the brightness curves of every level and style, and the whole chain.
        static void Colors(string file) {
            var text=new StringBuilder();
            foreach(int style in new[]{Light.Soft,Light.Sheet,Light.Dark})
                for(int level=-100;level<=100;level+=5)
                    text.Append("table ").Append(Light.Encode(level,style)).Append(' ').Append(Convert.ToBase64String(Light.Table(Light.Encode(level,style)))).Append('\n');
            const int side=64;
            var pixels=new byte[side*side*4];
            var random=new Random(7);
            random.NextBytes(pixels);
            for(int p=3;p<pixels.Length;p+=4)pixels[p]=255;
            text.Append("source ").Append(Convert.ToBase64String(pixels)).Append('\n');
            foreach(var v in new[]{
                new AdjustValues {Contrast=40},new AdjustValues {Contrast=-60},new AdjustValues {Saturation=50},new AdjustValues {Saturation=-100},
                new AdjustValues {Temperature=60},new AdjustValues {Temperature=-60},new AdjustValues {Sharpness=70},
                new AdjustValues {Contrast=10,Saturation=-20,Temperature=15,Sharpness=30},
                new AdjustValues {Brightness=Light.Encode(40,Light.Soft)},new AdjustValues {Brightness=Light.Encode(-40,Light.Soft)},
                new AdjustValues {Brightness=Light.Encode(60,Light.Dark)},new AdjustValues {Brightness=Light.Encode(30,Light.Sheet)},new AdjustValues {Brightness=Light.Encode(-30,Light.Sheet)},
            }) {
                var source=BitmapSource.Create(side,side,96,96,PixelFormats.Bgra32,null,pixels,side*4);
                source.Freeze();
                var made=ColorAdjust.Apply(source,v);
                var result=new FormatConvertedBitmap(made,PixelFormats.Bgra32,null,0);
                var bytes=new byte[side*side*4];
                result.CopyPixels(bytes,side*4,0);
                text.Append("apply ").Append(v.KeyText()).Append(' ').Append(Convert.ToBase64String(bytes)).Append('\n');
            }
            File.WriteAllText(file,text.ToString());
        }
    }
}
