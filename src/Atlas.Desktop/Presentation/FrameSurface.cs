using System.Runtime.InteropServices;
using Atlas.Optimizer;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Atlas.Desktop;

internal static class FrameSurface
{
    public static WriteableBitmap Update(Frame frame,WriteableBitmap? current=null)
    {
        var size=new PixelSize(frame.Width,frame.Height);
        var bitmap=current?.PixelSize==size?current:new WriteableBitmap(size,new Vector(96,96),PixelFormat.Bgra8888,AlphaFormat.Unpremul);
        using(var map=bitmap.Lock())
        {
            int stride=frame.Width*4;
            if(stride==map.RowBytes)Marshal.Copy(frame.Bgra,0,map.Address,checked(stride*frame.Height));
            else for(int y=0;y<frame.Height;y++)Marshal.Copy(frame.Bgra,y*stride,map.Address+y*map.RowBytes,stride);
        }
        return bitmap;
    }
}
