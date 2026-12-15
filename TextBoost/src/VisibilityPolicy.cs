using System;

namespace TextBoost
{
    // The output describes one generation request; it never describes a change to a Text, Font, mask or prefab.
    internal static class VisibilityPolicy
    {
        internal readonly struct Result
        {
            internal readonly int Size; // 0 = return the incoming generation settings intact, including native Best Fit.
            internal readonly bool OpenWidth, OpenHeight;
            internal Result(int size, bool width=false, bool height=false) { Size=size;OpenWidth=width;OpenHeight=height; }
        }
        internal enum Role { Ordinary, Readout, Flow, Vein }
        internal static Role Classify(Control c)
        {
            if(c==null)return Role.Ordinary;
            var k=c.Key;
            if(c.Section=="World.Veins")return Role.Vein;
            // These have native measurement/reflow or contain rich text, and can be one short line *today*.
            if(c.Section=="Tooltip.Item" || c.Section=="Tooltip.Button" ||
               k.IndexOf("Description",StringComparison.Ordinal)>=0 || k.IndexOf("Hint",StringComparison.Ordinal)>=0 ||
               k.IndexOf("ShareCode",StringComparison.Ordinal)>=0 || k=="History" || k=="Unlock")return Role.Flow;
            if(k.EndsWith("Count",StringComparison.Ordinal) || k.EndsWith("Amount",StringComparison.Ordinal) || k.EndsWith("Value",StringComparison.Ordinal) ||
               k=="Power" || k=="Speed" || k=="SlotLabel" || k.StartsWith("Reading",StringComparison.Ordinal))return Role.Readout;
            return Role.Ordinary;
        }
        private static bool Positive(float n) => n>0 && !float.IsInfinity(n);
        // Unitless, approximate advance. No glyph requests (which can repack a shared atlas), no
        // markup parsing and no unbounded walks of help text. For prose the native wrapper is authoritative.
        private static float ShortAdvance(string s)
        {
            if(s==null || s.Length==0)return 0;
            if(s.Length>40)return -1;
            int start=0,end=s.Length;
            while(start<end && s[start]==' ')start++; while(end>start && s[end-1]==' ')end--;
            float em=0;
            for(int i=start;i<end;i++)
            {
                char ch=s[i];if(ch=='\r'||ch=='\n'||ch=='\t'||ch=='<'||ch=='>'||ch=='\u2028'||ch=='\u2029'||char.IsSurrogate(ch))return -1;
                if(ch==' '||ch=='\u00a0'||ch=='\u202f')em+=0.32f;
                else if(ch>=0x2e80)em+=1f;
                else if(ch<128 && (char.IsPunctuation(ch) || ch=='|'))em+=0.4f;
                else em+=ch>='A' && ch<='Z'?0.69f:0.56f;
            }
            return em;
        }
        internal static float LineEm(int height,int imported) => height>0 && imported>0 ? Math.Min(3f,Math.Max(0.8f,(float)height/imported)) : 1.5f;
        private static int Limit(float room,float cost,int current)
        {
            if(!Positive(room)||!Positive(cost))return current;
            float n=room/cost;
            return n>=current ? current : Math.Max(1,(int)Math.Floor(n));
        }
        internal static Result Plan(Role role,int native,int target,float width,float height,float lineEm,string text,
            bool input,bool multilineInput,bool masked,bool wraps,bool truncates,bool nativeFit,int minFit,int maxFit,bool natural)
        {
            if(native<1 || target<1 || target==native)return default;
            if(target<native)
            {
                // A nominal 22 can already be natively fitted to 10. Forcing a requested 'shrink' to 18
                // can actually enlarge it and erase its only row. Leave the native solver in charge in
                // proven tight boxes; a 50% request below the native fit range still genuinely shrinks.
                if(nativeFit && truncates && maxFit>minFit && target>=minFit && Positive(width) && Positive(height) && !natural)
                {
                    float guess=ShortAdvance(text);bool tooTall=target*lineEm>height+1f;
                    if(tooTall || wraps && guess>0 && guess*target>width*Math.Max(1,(int)(height/(lineEm*target))))return default;
                }
                return new Result(target);
            }
            if(role==Role.Vein && !input && !masked)return new Result(target,true,true); // native explicit newlines; never relax an added viewport/editor.
            if(!Positive(height) || !Positive(width))return new Result(target); // unbounded measurement or not laid out yet
            float advance=ShortAdvance(text);
            bool readout=role==Role.Readout && advance>=0;
            bool compact=!input && role!=Role.Flow && advance>=0 && (readout || height<=native*lineEm*1.9f);
            bool protectedBox=input || masked;
            // Sensitive contexts keep BOTH of their original policies. Natural measurement of wrapped, reflowing
            // text must use the requested size rather than the previous box height, or expanding inputs get stuck.
            // Input caret calculation isn't a preferred-size query and sees the same size as the drawn text.
            if(!compact && ((!truncates && !input) || (natural && wraps && (role==Role.Flow || multilineInput || !input))))return new Result(target);
            // Never switch a scroll viewport / editing area off. A free-standing compact label can use modest
            // extra space, with a cap to keep extreme requests away from neighbouring buttons. Bound only
            // the first line of long text: it remains the game's job to wrap/scroll/reflow the remainder.
            float yRoom=height*(compact&&!protectedBox?1.60f:1f);
            int chosen=Limit(yRoom,lineEm,target);
            if(compact && !nativeFit && advance>0) chosen=Limit(width*(protectedBox?1f:1.35f),advance,chosen);
            bool widthPressure=advance>0 && width>0 && target*advance>width;
            // With native Best Fit the nominal size is NOT necessarily the displayed size. If the
            // enlargement would crowd out wrapped content, keep the native measuring loop and its
            // real min/max/spacing rather than forcing the nominal size as a supposed baseline.
            if(nativeFit && truncates && maxFit>minFit && maxFit>0 && maxFit<=target &&
               (chosen<=maxFit || (wraps && (advance<0 || advance*chosen>width*Math.Max(1,(int)(height/(chosen*lineEm)))))))
                return default;
            // No regression below the game's nominal size solely because of an approximate advance. If native
            // rendering already handled a tight input/viewport, fall back to it when there is no space to grow.
            if(protectedBox && chosen<=native && target>native)return default;
            chosen=Math.Max(native,chosen);
            bool openY=compact && !protectedBox;
            bool openX=openY && (readout || (wraps && widthPressure && text!=null && text.Length<=24));
            return new Result(chosen,openX,openY);
        }
        // Based on the installed Youthcat full + minimal sampling formula, NOT on an asserted Unity glyph limit.
        // Skip redundant supersampling only when it actually increases the requested raster above a conservative
        // per-request budget. Never change fontSize on a Font asset or try to repack/request its shared atlas.
        internal static bool AvoidExtraSampling(int size,float pixelsPerUnit)
        {
            if(size<1 || !Positive(pixelsPerUnit))return false;
            float u=1f/pixelsPerUnit;
            float high=Math.Max(0.25f,u>1f?u*0.5f:Math.Min(u,0.5f)), normal=Math.Max(0.25f,u);
            return high<normal && size/high>128.4999f;
        }
    }
}
