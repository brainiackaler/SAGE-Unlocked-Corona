using System;
using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
public static class Mark {
 public static void Main(){
 using(var dest = new BinaryWriter(File.Create("Corona.ico"))) {
 var sizes=new[]{16,24,32,48,64,128,256};
 dest.Write((short)0); dest.Write((short)1); dest.Write((short)sizes.Length);
 int offset=6+sizes.Length*16;
 byte[][] bodies=new byte[sizes.Length][];
 for(int i=0;i<sizes.Length;++i){
 int size=sizes[i];
 using(var b=new Bitmap(size,size))using(var g=Graphics.FromImage(b))using(var ms=new MemoryStream()){
 g.ScaleTransform(size/256f,size/256f);
 g.SmoothingMode=SmoothingMode.AntiAlias;
 var path=new GraphicsPath();
 path.AddArc(5,5,92,92,180,90);path.AddArc(159,5,92,92,270,90);path.AddArc(159,159,92,92,0,90);path.AddArc(5,159,92,92,90,90);path.CloseFigure();
 g.FillPath(new SolidBrush(Color.FromArgb(24,42,59)),path);
 using(var p=new Pen(Color.FromArgb(90,230,202),22)){g.DrawArc(p,45,55,166,166,146,248);}
 g.FillPolygon(Brushes.White,new[]{new Point(107,153),new Point(186,90),new Point(136,178)});
 g.FillEllipse(Brushes.White,100,139,42,42);
 b.Save(ms,ImageFormat.Png); bodies[i]=ms.ToArray();
 dest.Write((byte)size);dest.Write((byte)size);dest.Write((short)0);dest.Write((short)1);dest.Write((short)32);dest.Write(bodies[i].Length);dest.Write(offset);offset+=bodies[i].Length;
 }}
 foreach(var body in bodies)dest.Write(body);
 }}}
