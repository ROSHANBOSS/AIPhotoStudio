using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace AIPhotoStudio
{
    public static partial class LocalEdits
    {
        // The ordinary tone-mask grid is intentionally coarse. On an eye a single
        // interpolated cell can cross a thin frame or refill part of an erased iris.
        // Evaluate the same feathered strokes at pixel centers for the two detail brushes.
        private sealed class DetailBrush
        {
            private sealed class Segment
            {
                internal Stroke Stroke;
                internal EdgePlane Edge;
                internal int Width,Height;
                internal double X,Y,Dx,Dy,LengthSquared,Radius,Left,Top,Right,Bottom;
                internal double FiberStart,FiberLength,FiberRadius;
                internal Segment(Stroke stroke,Mark a,Mark b,int width,int height)
                {
                    Stroke=stroke;
                    var guided=stroke as EdgeStroke;Edge=guided==null?null:guided.Plane;Width=width;Height=height;
                    X=a.x*(width-1); Y=a.y*(height-1);
                    Dx=b.x*(width-1)-X; Dy=b.y*(height-1)-Y;
                    LengthSquared=Dx*Dx+Dy*Dy; Radius=stroke.radius*Math.Min(width,height);
                    Left=Math.Min(X,X+Dx)-Radius;Right=Math.Max(X,X+Dx)+Radius;
                    Top=Math.Min(Y,Y+Dy)-Radius;Bottom=Math.Max(Y,Y+Dy)+Radius;
                }
                internal double Weight(int x,int y,bool feather)
                {
                    if(x<Left||x>Right||y<Top||y>Bottom)return 0;
                    double opacity=Edge==null?1:Edge.Weight((x+.5)/Width,(y+.5)/Height);
                    if(opacity==0)return 0;
                    double px=x-X,py=y-Y;
                    double t=LengthSquared==0?0:Clamp((px*Dx+py*Dy)/LengthSquared,0,1);
                    double dx=px-t*Dx,dy=py-t*Dy;
                    if(FiberLength>0){
                        // A dragged line is one hair. Taper by total arc length, not
                        // by segment, so intermediate pointer events cannot leave knots.
                        double position=(FiberStart+t*Math.Sqrt(LengthSquared))/FiberLength;
                        double taper=Math.Sqrt(Math.Max(0,1-position))*(.72+.28*Clamp(position*8,0,1));
                        double center=Clamp(position*12,0,1)*Clamp((1-position)*5,0,1);
                        double half=FiberRadius*taper;
                        // A soft optical footprint prevents a hard, pen-like edge on
                        // portraits whose hair is finer than a preview pixel.
                        double spread=.43+.75*half;
                        double alpha=Math.Exp(-.5*(dx*dx+dy*dy)/(spread*spread));
                        return Stroke.strength*opacity*center*alpha*Math.Min(.77,half/spread);
                    }
                    double f=Clamp((feather&&(Stroke.kind=="maskPaint"||FrequencyBrush(Stroke.kind))?1.15:3)*(1-Math.Sqrt(dx*dx+dy*dy)/Radius),0,1);
                    return f*f*(3-2*f)*Stroke.strength*opacity;
                }
            }
            private readonly int width,height,columns,rows;
            private readonly List<Segment>[] tiles;
            internal DetailBrush(Stroke[] strokes,int width,int height,CancellationToken cancel,bool brow=false)
            {
                this.width=width;this.height=height;
                int count=strokes.Sum(s=>s.points.Length);
                // Bound index size for a complex mask whose strokes all span the image.
                int side=Math.Min(40,Math.Max(1,(int)Math.Sqrt(240000.0/Math.Max(1,count))));
                columns=Math.Max(1,(int)Math.Ceiling((double)side*width/Math.Max(width,height)));
                rows=Math.Max(1,(int)Math.Ceiling((double)side*height/Math.Max(width,height)));
                tiles=new List<Segment>[columns*rows];
                foreach(var stroke in strokes)
                {
                    cancel.ThrowIfCancellationRequested();
                    if(stroke.strength==0)continue;
                    bool fiber=brow&&stroke.kind=="maskPaint";
                    Mark[] track=stroke.points;
                    double length=0,arc=0;
                    if(fiber){
                        if(track.Length>2){
                            // Cut sharp pointer corners while preserving both endpoints.
                            var smooth=new List<Mark>{track[0]};
                            for(int i=1;i<track.Length;i++){
                                Mark p=track[i-1],q=track[i];
                                smooth.Add(new Mark{x=.75*p.x+.25*q.x,y=.75*p.y+.25*q.y});
                                smooth.Add(new Mark{x=.25*p.x+.75*q.x,y=.25*p.y+.75*q.y});
                            }
                            smooth.Add(track[track.Length-1]);track=smooth.ToArray();
                        }
                        for(int i=1;i<track.Length;i++){
                            Mark a=track[i-1],b=track[i];
                            double dx=(b.x-a.x)*(width-1),dy=(b.y-a.y)*(height-1);
                            length+=Math.Sqrt(dx*dx+dy*dy);
                        }
                        if(length<.001*Math.Min(width,height))continue;
                    }
                    for(int k=0;k<Math.Max(1,track.Length-1);k++)
                    {
                        var s=new Segment(stroke,track[k],track[Math.Min(k+1,track.Length-1)],width,height);
                        if(fiber){
                            if(s.LengthSquared<1e-12)continue;
                            s.FiberStart=arc;s.FiberLength=length;
                            s.FiberRadius=Math.Min(Math.Min(.0022*Math.Min(width,height),.16*length),.13*s.Radius);
                            arc+=Math.Sqrt(s.LengthSquared);
                        }
                        int right=Column(s.Right),bottom=Row(s.Bottom);
                        for(int row=Row(s.Top);row<=bottom;row++)for(int col=Column(s.Left);col<=right;col++)
                        {
                            int index=row*columns+col;
                            if(tiles[index]==null)tiles[index]=new List<Segment>();
                            tiles[index].Add(s);
                        }
                    }
                }
            }
            private int Column(double x){return (int)Clamp(Math.Floor(x*columns/width),0,columns-1);}
            private int Row(double y){return (int)Clamp(Math.Floor(y*rows/height),0,rows-1);}
            private static double Blend(double mask,Stroke stroke,double weight)
            {
                return stroke.kind=="maskErase"||stroke.kind=="detailErase"?mask*(1-weight):mask+(1-mask)*weight;
            }
            internal double At(int x,int y,double initial=0,bool feather=false)
            {
                var candidates=tiles[Row(y)*columns+Column(x)];
                if(candidates==null)return initial;
                Stroke previous=candidates[0].Stroke;
                double result=initial,weight=0;
                foreach(var s in candidates)
                {
                    if(s.Stroke!=previous){result=Blend(result,previous,weight);previous=s.Stroke;weight=0;}
                    if(weight<s.Stroke.strength)weight=Math.Max(weight,s.Weight(x,y,feather));
                }
                return Blend(result,previous,weight);
            }
        }
    }
}
