using System;
using System.Text;
using System.IO;
using System.Drawing;
using System.Reflection;
class Fixture {
 static void Main(){
  foreach(bool image in new[]{false,true}){
   var s=new Session();
   using(var ms=new MemoryStream()){
    if(image){
     ms.WriteByte(2);
     using(var bmp=new Bitmap(16,16))using(var png=new MemoryStream()){
       bmp.SetPixel(0,0,Color.Coral);bmp.Save(png,System.Drawing.Imaging.ImageFormat.Png);png.WriteTo(ms);
     }
    }else{
     ms.WriteByte(1);var b=Encoding.UTF8.GetBytes("手机接收 📎\nhttps://example.org");ms.Write(b,0,b.Length);
    }
    s.Prepare(ms.ToArray());
    Console.WriteLine(Convert.ToBase64String(s.keys));
    foreach(string f in new[]{"sealedItem","receipt"})Console.WriteLine(Convert.ToBase64String((byte[])typeof(Session).GetField(f,BindingFlags.Instance|BindingFlags.NonPublic).GetValue(s)));
    s.Stop();
   }
  }
 }
}
