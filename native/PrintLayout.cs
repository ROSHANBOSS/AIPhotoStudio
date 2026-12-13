#if !STABLE
using System;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AIPhotoStudio
{
    // Resolve physical dimensions before scaling the preview so that both
    // paths use the same page, cell boundaries, bleed and crop positions.
    internal sealed class PrintLayout
    {
        internal readonly int Width,Height,Margin,Gap;
        internal readonly Int32Rect[] Cells;
        private readonly bool fit;
        private static int Pixels(double mm){return (int)Math.Round(mm*300/25.4);}
        internal PrintLayout(string paper,int count,int margin,int spacing,bool landscape,bool keepWhole,int bleed)
        {
            if(count<1||count>4||margin<0||margin>20||spacing<0||spacing>12||
               (bleed!=0&&bleed!=3)|| (bleed>0&&(margin!=0||keepWhole)))
                throw new ArgumentException("请检查纸张、留边和出血设置。");
            int w,h;
            switch(paper){
                case "a4":w=Pixels(210);h=Pixels(297);break;
                case "a5":w=Pixels(148);h=Pixels(210);break;
                case "6in":w=1200;h=1800;break;
                default:throw new ArgumentException("不支持该纸张。");
            }
            Width=(landscape?h:w)+2*Pixels(bleed);
            Height=(landscape?w:h)+2*Pixels(bleed);
            Gap=Pixels(spacing);Margin=Pixels(margin);fit=keepWhole;
            int columns=count==1?1:count==2&&!landscape?1:2;
            int rows=(count+columns-1)/columns;
            Cells=new Int32Rect[count];
            for(int i=0;i<count;i++){
                int row=i/columns,col=i%columns;
                int cols=(count==3&&row==1)?1:columns;
                int dx=Width-2*Margin-(cols-1)*Gap,dy=Height-2*Margin-(rows-1)*Gap;
                Cells[i]=new Int32Rect(Margin+dx*col/cols+Gap*col,Margin+dy*row/rows+Gap*row,
                    dx*(col+1)/cols-dx*col/cols,dy*(row+1)/rows-dy*row/rows);
            }
        }
        internal BitmapSource Render(Func<int,BitmapSource> read,double[] x,double[] y,bool save,CancellationToken cancel)
        {
            double scale=save?1:720d/Math.Max(Width,Height);
            Func<int,int> at=value=>(int)Math.Round(value*scale);
            int w=at(Width),h=at(Height);
            var page=new WriteableBitmap(w,h,300,300,PixelFormats.Rgba64,null);
            var block=new ushort[w*32*4];
            for(int n=0;n<block.Length;n++)block[n]=65535;
            for(int top=0;top<h;top+=32){
                cancel.ThrowIfCancellationRequested();
                page.WritePixels(new Int32Rect(0,top,w,Math.Min(32,h-top)),block,w*8,0);
            }
            for(int i=0;i<Cells.Length;i++){
                cancel.ThrowIfCancellationRequested();
                var cell=Cells[i];int left=at(cell.X),top=at(cell.Y);
                int cw=at(cell.X+cell.Width)-left,ch=at(cell.Y+cell.Height)-top;
                var target=new ExportCanvas{Width=cw,Height=ch,Pad=fit,Background="#ffffff",X=x[i],Y=y[i]};
                var image=target.Apply(read(i),cancel);
                for(int row=0;row<ch;row+=32){
                    cancel.ThrowIfCancellationRequested();
                    int lines=Math.Min(32,ch-row);
                    image.CopyPixels(new Int32Rect(0,row,cw,lines),block,cw*8,0);
                    if(!fit)for(int p=0;p<lines*cw*4;p+=4){
                        if(block[p+3]==65535)continue;
                        double a=block[p+3]/65535d;
                        for(int c=0;c<3;c++)block[p+c]=ImagingRecipe.U16(ImagingRecipe.EncodeBounded(
                            a*ImagingRecipe.Linear[block[p+c]]+(1-a)));
                        block[p+3]=65535;
                    }
                    page.WritePixels(new Int32Rect(left,top+row,cw,lines),block,cw*8,0);
                }
            }
            page.Freeze();return page;
        }
    }
}
#endif
