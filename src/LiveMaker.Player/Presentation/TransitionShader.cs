namespace LiveMaker.Player.Presentation;

// Raster formulas are deterministic player policies; the native interface and units are documented in effects.md.
internal static class TransitionShader
{
    internal const string Fragment = """
        #version 330
        in vec2 fragTexCoord;
        uniform sampler2D texture0;
        uniform sampler2D nextImage;
        uniform sampler2D maskImage;
        uniform sampler2D blurredImage;
        uniform vec2 outputSize, logicalSize, maskSize, parameters;
        uniform vec4 area;
        uniform int effect, reverse, differenceOnly, hasMask, screenPhase;
        uniform float progress, durationMs;
        out vec4 finalColor;
        const float PI = 3.141592653589793;
        vec2 uv(vec2 p) { vec2 q = (area.xy + p * area.zw) / outputSize; return vec2(q.x, 1.0-q.y); }
        vec4 sampleImage(bool next, vec2 p) {
            if (any(lessThan(p, vec2(0))) || any(greaterThan(p, vec2(1)))) return vec4(0);
            return next ? texture(nextImage, uv(p)) : texture(texture0, uv(p));
        }
        float hash(vec2 p) {
            uvec2 q = uvec2(p); uint n = q.x * 1664525u + q.y * 1013904223u + 2246822519u;
            n ^= n >> 16; n *= 2246822519u; n ^= n >> 13;
            return float(n & 65535u) / 65536.0;
        }
        float stagger(float index, float count) {
            float delay = clamp(parameters.y, 0.0, durationMs / max(1.0, count));
            float activeMs = max(1.0, durationMs - max(0.0, count-1.0) * delay);
            return clamp((progress * durationMs - index * delay) / activeMs, 0.0, 1.0);
        }
        vec4 colorFade(vec4 a, vec4 b, vec3 color, float p) {
            return p < 0.5 ? mix(a, vec4(color,1), p*2.0) : mix(vec4(color,1),b,p*2.0-1.0);
        }
        vec2 rotatePoint(vec2 p, float angle) { float c=cos(angle),s=sin(angle); return mat2(c,s,-s,c)*p; }
        vec4 blur(bool next, vec2 p, float radius) {
            vec4 c=vec4(0);
            for(int x=-1;x<=1;x++) for(int y=-1;y<=1;y++) c+=sampleImage(next,clamp(p+vec2(x,y)*radius/logicalSize,0.0,1.0));
            return c/9.0;
        }
        // The 32-bit surface blit skips equal pixels; otherwise its byte weights sum
        // to 255 and it shifts the accumulated channels right by eight.
        vec3 blendBlur(vec3 sharp, vec3 soft, int weight) {
            if(weight==0 || all(equal(sharp, soft))) return sharp;
            return floor((round(sharp*255.0)*float(255-weight)+round(soft*255.0)*float(weight))/256.0)/255.0;
        }
        void main() {
            vec2 pixel=vec2(fragTexCoord.x,1.0-fragTexCoord.y)*outputSize;
            vec2 p=(pixel-area.xy)/area.zw;
            if(any(lessThan(p,vec2(0))) || any(greaterThanEqual(p,vec2(1)))) { finalColor=texture(nextImage,fragTexCoord); return; }
            vec4 a=sampleImage(false,p), b=sampleImage(true,p);
            float t=progress, direction=reverse!=0 ? -1.0:1.0;
            if(effect==0 || t>=1.0) { finalColor=b; return; }
            // The native screen WHITE/BLACK and BLURWHITE/BLURBLACK draw the entire
            // surface. A per-pixel difference mask would expose the next image's silhouette.
            if(screenPhase>=0) {
                int k=screenPhase;
                vec3 rgb;
                int level;
                if(effect==25 || effect==26) {
                    vec3 soft=texture(blurredImage,fragTexCoord).rgb;
                    if(k<256) rgb=blendBlur(a.rgb,soft,k);
                    else if(k>=384) rgb=blendBlur(b.rgb,soft,639-k);
                    else rgb=soft;
                    level=4*max(0,min(k-256,383-k));
                } else {
                    rgb=k<256?a.rgb:b.rgb;
                    level=min(k,511-k);
                }
                float shift=float(level)*(effect==12 || effect==25 ? 1.0:-1.0)/255.0;
                finalColor=vec4(clamp(rgb+shift,0.0,1.0),1);
                return;
            }
            if(differenceOnly!=0 && all(lessThan(abs(a-b),vec4(0.5/255.0)))) { finalColor=b; return; }
            if(t<=0.0) { finalColor=effect==14 ? vec4(1):a; return; }
            vec4 result=mix(a,b,t);
            if(effect==1) {
                vec4 moved=sampleImage(true,p-parameters*(1.0-t)/logicalSize);
                result=mix(a,moved,t);
            } else if(effect>=2 && effect<=5) {
                bool horizontal=effect==2 || effect==4;
                float size=horizontal?logicalSize.x:logicalSize.y;
                float width=parameters.x>0.0?parameters.x:16.0;
                float coord=(horizontal?p.x:p.y)*size;
                if(reverse!=0) coord=size-coord;
                float index=floor(coord/width), count=ceil(size/width), local=fract(coord/width);
                float reveal=stagger(index,count);
                if(local<reveal) {
                    vec2 q=p;
                    if(effect>=4) {
                        float shifted=(index+local/max(reveal,0.0001))*width;
                        if(reverse!=0) shifted=size-shifted;
                        if(horizontal) q.x=shifted/size; else q.y=shifted/size;
                    }
                    result=sampleImage(true,q);
                } else result=a;
            } else if(effect==6 || effect==7) {
                vec2 axis=effect==6?vec2(1,0):vec2(0,1);
                vec2 oldp=p+axis*t*direction, newp=p-axis*(1.0-t)*direction;
                result=sampleImage(false,oldp)+sampleImage(true,newp);
            } else if(effect>=8 && effect<=10) {
                float size=parameters.x>0.0?parameters.x:32.0;
                vec2 counts=ceil(logicalSize/size), cell=floor(p*logicalSize/size), local=fract(p*logicalSize/size);
                if(reverse!=0) cell=counts-1.0-cell;
                float index=effect==9?cell.x:effect==10?cell.y:cell.x+cell.y;
                float count=effect==9?counts.x:effect==10?counts.y:counts.x+counts.y-1.0;
                float reveal=stagger(index,count);
                result=max(abs(local.x-0.5),abs(local.y-0.5))*2.0<reveal?b:a;
            } else if(effect==11) {
                ivec2 q=ivec2(floor(p*logicalSize)); int rank=0;
                for(int i=0;i<3;i++) { int x=(q.x>>i)&1,y=(q.y>>i)&1; rank=rank*4+((x^y)*2+y); }
                float threshold=(float(rank)+0.5)/64.0;
                if(reverse!=0) threshold=1.0-threshold;
                result=t>=threshold?b:a;
            } else if(effect==12 || effect==13) result=colorFade(a,b,vec3(effect==12?1:0),t);
            else if(effect==14) result=mix(vec4(1),b,t);
            else if(effect==15) {
                float block=max(1.0,floor(sin(t*PI)*min(64.0,min(logicalSize.x,logicalSize.y)/4.0)));
                vec2 q=clamp((floor(p*logicalSize/block)+0.5)*block/logicalSize,0.0,1.0);
                result=mix(sampleImage(false,q),sampleImage(true,q),t);
            } else if(effect==16 || effect==17) {
                float coord=(effect==16?p.x*logicalSize.x:p.y*logicalSize.y)/16.0;
                float local=fract(coord); if(mod(floor(coord),2.0)==0.0) local=1.0-local;
                if(reverse!=0) local=1.0-local;
                result=local<t?b:a;
            } else if(effect==18 || effect==36) {
                float radius=length((p-0.5)*logicalSize)/length(logicalSize*0.5);
                if(reverse!=0) radius=1.0-radius;
                float blend=effect==18?smoothstep(radius-0.08,radius+0.08,t):step(radius,t);
                result=mix(a,b,blend);
            } else if(effect>=19 && effect<=21) {
                if(hasMask==0) result=effect==19?mix(a,b,t):colorFade(a,b,vec3(effect==20?1:0),t);
                else {
                    vec4 mask=texture(maskImage,fract(p*logicalSize/maskSize));
                    float threshold=1.0-dot(mask.rgb,vec3(0.299,0.587,0.114));
                    if(reverse!=0) threshold=1.0-threshold;
                    float blend=clamp((t*1.2-threshold)/0.2,0.0,1.0);
                    result=effect==19?mix(a,b,blend):colorFade(a,b,vec3(effect==20?1:0),blend);
                }
            } else if(effect==22 || effect==23) {
                float scale=effect==22?1.0-t:t;
                float angle=parameters.x/256.0*2.0*PI*(effect==22?t:1.0-t)*direction;
                vec2 q=rotatePoint((p-0.5)*logicalSize,-angle)/max(scale,0.0001)/logicalSize+0.5;
                vec4 layer=sampleImage(effect==23,q); vec4 background=effect==22?b:a;
                result=background*(1.0-layer.a)+layer;
            } else if(effect==24) {
                vec2 v=(p-0.5)*logicalSize; float r=length(v);
                float amplitude=parameters.x!=0.0?parameters.x:5.0;
                vec2 offset=normalize(v+vec2(0.0001))*sin(r/12.0-direction*t*PI*8.0)*amplitude*sin(t*PI)/logicalSize;
                result=mix(sampleImage(false,clamp(p+offset,0.0,1.0)),sampleImage(true,clamp(p-offset,0.0,1.0)),t);
            } else if(effect==25 || effect==26) result=colorFade(blur(false,p,12.0*t),blur(true,p,12.0*(1.0-t)),vec3(effect==25?1:0),t);
            else if(effect==27 || effect==28) {
                bool h=effect==27; float wave=sin((h?p.y:p.x)*PI*4.0+t*PI*2.0)*sin(t*PI)*0.2*direction;
                vec2 offset=h?vec2(wave,0):vec2(0,wave);
                result=mix(sampleImage(false,clamp(p+offset,0.0,1.0)),sampleImage(true,clamp(p-offset,0.0,1.0)),t);
            } else if(effect==29) {
                float size=parameters.x>0.0?parameters.x:32.0;
                float column=floor(p.x*logicalSize.x/size), count=ceil(logicalSize.x/size);
                float fall=stagger(reverse!=0?count-1.0-column:column,count);
                vec2 q=p-vec2(0,fall*fall*1.5);
                vec4 layer=sampleImage(false,q); result=b*(1.0-layer.a)+layer;
            } else if(effect==30) {
                vec2 center=parameters/logicalSize;
                vec2 q=center+(p-center)*(1.0-t);
                result=mix(sampleImage(false,q),b,t);
            } else if(effect==31 || effect==34 || effect==35) {
                vec2 v=(p-0.5)*logicalSize;
                float angle=fract((atan(v.y,v.x)+PI/2.0)/(2.0*PI)-parameters.x/256.0);
                if(reverse!=0) angle=1.0-angle;
                float rank=effect==31?angle:effect==34?min(angle,1.0-angle)*2.0:abs(fract(angle*2.0)-0.5)*2.0;
                result=rank<t?b:a;
            } else if(effect==32 || effect==33) {
                bool h=effect==32;
                float coord=h?p.x:p.y;
                float distorted=clamp(coord+sin(coord*PI)*sin(t*PI)*0.4*direction,0.0,1.0);
                vec2 q=h?vec2(distorted,p.y):vec2(p.x,distorted);
                result=mix(sampleImage(false,q),sampleImage(true,2.0*p-q),t);
            } else if(effect==37 || effect==38) {
                float size=parameters.x>0.0?parameters.x:32.0;
                vec2 counts=ceil(logicalSize/size), cell=floor(p*logicalSize/size);
                float rank;
                if(effect==38) rank=hash(cell);
                else {
                    float ring=min(min(cell.x,cell.y),min(counts.x-1.0-cell.x,counts.y-1.0-cell.y));
                    vec2 extent=counts-2.0*ring, q=cell-ring;
                    float before=counts.x*counts.y-extent.x*extent.y;
                    float edge=q.y==0.0?q.x:q.x==extent.x-1.0?extent.x-1.0+q.y:q.y==extent.y-1.0?2.0*extent.x+extent.y-3.0-q.x:2.0*extent.x+2.0*extent.y-4.0-q.y;
                    rank=(before+edge+0.5)/(counts.x*counts.y);
                }
                if(reverse!=0) rank=1.0-rank;
                result=rank<t?b:a;
            }
            finalColor=clamp(result,0.0,1.0);
        }
        """;
}
