using System;
using System.IO;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
public static class SilhouetteSweep{
 static void Raster(float[] g,ulong[] buf,int stride,int pp,double az,double el,double[] center){
 double ux=-Math.Sin(az)*pp,uy=Math.Cos(az)*pp,vx=-uy*Math.Sin(el),vy=ux*Math.Sin(el),vz=Math.Cos(el)*pp;
 double cx=40*pp-.5-ux*center[0]-uy*center[1],cy=40*pp-.5-vx*center[0]-vy*center[1]-vz*center[2];
 for(int i=0;i<g.Length;i+=9){
 double ax=cx+ux*g[i]+uy*g[i+1],ay=cy+vx*g[i]+vy*g[i+1]+vz*g[i+2];
 double bx=cx+ux*g[i+3]+uy*g[i+4],by=cy+vx*g[i+3]+vy*g[i+4]+vz*g[i+5];
 double dx=cx+ux*g[i+6]+uy*g[i+7],dy=cy+vx*g[i+6]+vy*g[i+7]+vz*g[i+8];
 if(ay>by){(ay,by)=(by,ay);(ax,bx)=(bx,ax);}
 if(ay>dy){(ay,dy)=(dy,ay);(ax,dx)=(dx,ax);}
 if(by>dy){(by,dy)=(dy,by);(bx,dx)=(dx,bx);}
 int y0=(int)Math.Ceiling(ay),y1=(int)Math.Ceiling(dy);
 if(y0>=y1)continue;
 double ad=(dx-ax)/(dy-ay),ab=by==ay?0:(bx-ax)/(by-ay),bd=dy==by?0:(dx-bx)/(dy-by);
 for(int y=y0;y<y1;y++){
 double l=ax+(y-ay)*ad,r=y<by?ax+(y-ay)*ab:bx+(y-by)*bd;
 int x=(int)Math.Ceiling(Math.Min(l,r)),z=(int)Math.Ceiling(Math.Max(l,r))-1;
 if(z<x)continue;
 int a=y*stride+(x>>6),b=y*stride+(z>>6);
 ulong p=ulong.MaxValue<<x,q=ulong.MaxValue>>(63-(z&63));
 if(a==b)buf[a]|=p&q;
 else{buf[a]|=p; for(int j=a+1;j<b;j++)buf[j]=ulong.MaxValue;buf[b]|=q;}
 }
 }
 }

 // Offline inspection only. Keep the original shared-base entry point for existing jobs.
 public static void Compare(string root, string output, string[] parts, int step, int pp, int jobs)
 {
     Measure(root,output,parts,"Mesh",false,Array.Empty<double>(),step,pp,jobs);
 }

 // A stack joins all sections. For replaceable modules compare each with the same base.
 public static void Measure(string root, string output, string[] parts, string meshTag,
                            bool stack, double[] anchor, int step, int pp, int jobs)
 {
     if (anchor.Length!=0 && (anchor.Length!=3 || anchor.Any(x=>!double.IsFinite(x))))
         throw new ArgumentException("Expected an empty anchor or an XYZ point");
     if (new[]{meshTag,output}.Concat(parts).Any(s=>string.IsNullOrEmpty(s)||s.Any(ch=>!char.IsLetterOrDigit(ch))))
         throw new ArgumentException("Invalid input or output tag");
     if (pp<4||pp>64||pp%4!=0||step<=0||90%step!=0||jobs<1||jobs>32||parts.Length<1||(stack&&parts.Length<2))
         throw new ArgumentException("Invalid sweep specification");
     var data=new float[2*parts.Length][];
     int next=0;
     var mean=new double[3];var maxRadius=0.0;
     foreach(var part in parts)
     foreach(var tag in new[]{"VXL",meshTag})
     {
         var bytes=File.ReadAllBytes(Path.Combine(root,tag+"_"+part+".bin"));
         if(bytes.Length==0 || bytes.Length%36!=0) throw new FormatException("Expected triangles");
         var values=new float[bytes.Length/4];Buffer.BlockCopy(bytes,0,values,0,bytes.Length);
         data[next++]=values;
     }
     for(int axis=0;axis<3;axis++)
     {
         double lo=double.MaxValue,hi=double.MinValue;
         foreach(var values in data)
         for(int i=axis;i<values.Length;i+=3)
         {
             if(!float.IsFinite(values[i]))throw new FormatException("Non-finite coordinate");
             lo=Math.Min(lo,values[i]);hi=Math.Max(hi,values[i]);
         }
         mean[axis]=anchor.Length==0 ? (lo+hi)*.5 : anchor[axis];
     }
     foreach(var values in data)
     for(int i=0;i<values.Length;i+=3)
     {
         double x=values[i]-mean[0],y=values[i+1]-mean[1],z=values[i+2]-mean[2];
         maxRadius=Math.Max(maxRadius,Math.Sqrt(x*x+y*y+z*z));
     }
     if (maxRadius>39.5)throw new ArgumentException("Projection exceeds 80-unit canvas");
     var angles=new List<(int az,int el)>();
     for(int el=0;el<=90;el+=step)
     for(int az=0;az<(el==90?1:el==0?180:360);az+=step)angles.Add((az,el));
     string[] rows=new string[angles.Count];int size=pp*pp*100;
     Parallel.For(0,angles.Count,new ParallelOptions{MaxDegreeOfParallelism=jobs},
       ()=>new[]{new ulong[size],new ulong[size],new ulong[size],new ulong[size]},
       (idx,unused,buf)=>
       {
         var ang=angles[idx];double az=ang.az*Math.PI/180,el=ang.el*Math.PI/180;
         var row=new System.Text.StringBuilder().Append(ang.az).Append(',').Append(ang.el);
         var a=buf[0];var b=buf[1];var c=buf[2];var d=buf[3];
         for(int t=0;t<parts.Length;t++)
         {
             for(int m=0;m<2;m++)
             {
                 var dst=buf[(t==0?0:2)+m];
                 Array.Clear(dst);
                 Raster(data[t*2+m],dst,pp*5/4,pp,az,el,mean);
             }
             bool combine=t>0&&(!stack||t==parts.Length-1);
             int inter=0,union=0,combI=0,combU=0;
             for(int j=0;j<size;j++)
             {
                 ulong p=t==0?a[j]:c[j], q=t==0?b[j]:d[j];
                 if(combine)
                 {
                     ulong left=a[j]|p,right=b[j]|q;
                     combI+=BitOperations.PopCount(left&right);
                     combU+=BitOperations.PopCount(left|right);
                 }
                 else if(stack&&t>0)
                 {
                     a[j]|=p;
                     b[j]|=q;
                 }
                 inter+=BitOperations.PopCount(p&q);union+=BitOperations.PopCount(p|q);
             }
             row.Append(',').Append(Percent(inter,union));
             if(combine)row.Append(',').Append(Percent(combI,combU));
         }
         rows[idx]=row.ToString();
         return buf;
       },buffer=>{});
     var fields=stack?parts.Append("all"):parts.Take(1).Concat(parts.Skip(1).SelectMany(p=>new[]{p,"with_"+p}));
     var head="az,el,"+string.Join(",",fields);
     File.WriteAllLines(Path.Combine(root,output+".csv"),new[]{head}.Concat(rows));
     Console.WriteLine("{0}: {1} views, {2} parts, {3}px/u; radius {4:F3}",
                       output,angles.Count,parts.Length,pp,maxRadius);
 }
 private static string Percent(int num, int den)
 {
     if(den==0)throw new InvalidOperationException("Empty projection");
     return (100.0*num/den).ToString("F5",System.Globalization.CultureInfo.InvariantCulture);
 }
}
