using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WindowsTroubleshootingToolkit;

// QR Model 2, version 4-L, byte mode. One 80-byte data block, 20 parity bytes.
// A fixed mask makes the output deterministic for inventory labels.
internal static class AssetCode
{
    internal static bool[,] Matrix(string text)
    {
        if(text.Length is <1 or >78||text.Any(c=>c<' '||c>'~'))throw new ArgumentException("Use 1–78 printable ASCII characters.");
        var bits=new List<bool>();
        void Push(int value,int length){for(int i=length-1;i>=0;i--)bits.Add(((value>>i)&1)==1);}
        Push(4,4);Push(text.Length,8);
        foreach(var b in Encoding.ASCII.GetBytes(text))Push(b,8);
        Push(0,4);
        for(int i=0;bits.Count<640;i++)Push(i%2==0?236:17,8);
        static int Multiply(int a,int b)
        {
            int n=0;
            while(b>0){if((b&1)!=0)n^=a;b>>=1;a<<=1;if(a>=256)a^=0x11d;}
            return n;
        }
        int[] generator=[1];
        int root=1;
        for(int i=0;i<20;i++)
        {
            int[] next=new int[generator.Length+1];
            for(int j=0;j<generator.Length;j++){next[j]^=generator[j];next[j+1]^=Multiply(generator[j],root);}
            generator=next;root=Multiply(root,2);
        }
        int[] words=new int[100];
        for(int i=0;i<640;i++)if(bits[i])words[i/8]|=128>>(i%8);
        for(int i=0;i<80;i++)
        {
            int v=words[i];
            for(int j=0;j<generator.Length;j++)words[i+j]^=Multiply(generator[j],v);
        }
        foreach(int b in words.Skip(80))Push(b,8);
        const int n=33;
        bool[,] m=new bool[n,n],used=new bool[n,n];
        void Mark(int x,int y,bool black)
        {
            if(x<0||y<0||x>=n||y>=n)return;
            m[y,x]=black;used[y,x]=true;
        }
        for(int k=0;k<n;k++){Mark(6,k,k%2==0);Mark(k,6,k%2==0);}
        foreach(var (x,y) in new[]{(3,3),(29,3),(3,29),(26,26)})
        {
            bool alignment=x==26;
            int size=alignment?2:4;
            for(int dx=-size;dx<=size;dx++)for(int dy=-size;dy<=size;dy++)
            {
                int r=Math.Max(Math.Abs(dx),Math.Abs(dy));
                Mark(x+dx,y+dy,alignment?r!=1:r is not (2 or 4));
            }
        }
        bool Format(int i)=>((0x77c4>>i)&1)!=0;
        for(int i=0;i<6;i++)Mark(8,i,Format(i));
        Mark(8,7,Format(6));Mark(8,8,Format(7));Mark(7,8,Format(8));
        for(int i=9;i<15;i++)Mark(14-i,8,Format(i));
        for(int i=0;i<8;i++)Mark(n-1-i,8,Format(i));
        for(int i=8;i<15;i++)Mark(8,n-15+i,Format(i));
        Mark(8,n-8,true);
        int index=0;
        bool up=true;
        for(int col=n-1;col>0;col-=2)
        {
            if(col==6)col--;
            for(int pos=0;pos<n;pos++)for(int j=0;j<2;j++)
            {
                int y=up?n-1-pos:pos,x=col-j;
                if(used[y,x])continue;
                m[y,x]=(index<bits.Count && bits[index])^((x+y)%2==0);
                index++;
            }
            up=!up;
        }
        return m;
    }

    internal static BitmapSource Image(string data)
    {
        var grid=Matrix(data);
        const int size=410;
        byte[] pixels=Enumerable.Repeat((byte)255,size*size).ToArray();
        for(int y=40;y<370;y++)for(int x=40;x<370;x++)
            if(grid[y/10-4,x/10-4])pixels[y*size+x]=0;
        var image=BitmapSource.Create(size,size,96,96,PixelFormats.Gray8,null,pixels,size);
        image.Freeze();return image;
    }
}
