// Skinned athlete for Three.js. The baked mesh (trainer.bin) and the rig (skin.js → bones)
// are unchanged; this file turns them into physically lit materials. Shading logic for the
// kit, face and muscle maps runs in the bind pose so every contour travels with the mesh.
import {BufferGeometry,BufferAttribute,Mesh,MeshPhysicalMaterial,MeshDepthMaterial,RGBADepthPacking,Matrix4,CanvasTexture} from './three.min.js';
import {bones} from './skin.js';

const hairline=`
float hHair(vec3 r){
    float x=abs(r.x);
    float temple=smoothstep(.68,.76,x)*(1.-smoothstep(8.1,8.3,r.y))*smoothstep(.1,.25,r.z);
    float line=7.34+1.49*smoothstep(-.30,1.49,r.z)-.39*x*x+.06*sin(r.x*6.);
    line+=.36*smoothstep(.55,.79,x)*(1.-smoothstep(.42,.93,r.z));
    return smoothstep(-.06,.07,r.y-line)*(1.-temple);
}
`;

// Shared by the lit body and its shadow caster.
const vertexHead=`
${hairline}
attribute float hOcc;
attribute vec4 hIds, hWts;
uniform mat4 hJoints[14];
uniform float hBreath, hBlink;
uniform bool hFemale;
uniform int hExercise;
varying vec3 hRest;
varying vec4 hLimbs;
varying vec2 hShade;
vec3 hPos;
mat3 hNormalM;
void hSkin(){
    vec4 w=hWts/dot(hWts,vec4(1.));
    mat4 m=hJoints[int(hIds.x)]*w.x+hJoints[int(hIds.y)]*w.y+hJoints[int(hIds.z)]*w.z+hJoints[int(hIds.w)]*w.w;
    vec4 groups=mod(hIds-2.,6.);
    vec4 valid=step(vec4(2.),hIds)*w;
    hLimbs=vec4(dot(valid,1.-step(vec4(2.),groups)),dot(valid,step(vec4(3.),groups)),dot(valid,step(vec4(5.),groups)),dot(valid,1.-step(vec4(1.),abs(groups-2.))));
    vec3 rest=position;
    hRest=rest;
    vec3 bind=rest;
    if(rest.y>2.26 && rest.y<6.45 && hLimbs.y<.15){
        float rib=sin(3.141593*(rest.y-2.26)/4.19);
        bind.z+=hBreath*.076*rib*max(normal.z,0.);
        bind.x*=1.+.014*rib*hBreath;
        bind.y+=.023*rib*hBreath;
    }
    if(rest.y<2.3 && rest.y>-.82 && hLimbs.y<.1){
        bind.z+=normal.z*.058;
        bind.x+=normal.x*.045;
    }
    if(hFemale){
        float jaw=smoothstep(6.91,7.27,rest.y)*(1.-smoothstep(7.43,8.05,rest.y));
        bind.x*=1.-.098*jaw;
        float neck=smoothstep(6.09,6.81,rest.y)*(1.-smoothstep(6.92,7.24,rest.y));
        bind.x*=1.-.12*neck;
        bind.z-=.042*smoothstep(1.45,1.71,rest.z)*jaw;
    }
    if(rest.y>7.){
        float volume=hHair(rest)*smoothstep(7.05,8.55,rest.y);
        bind+=normal*volume*.135;
    }
    if(rest.z>1.3 && abs(rest.y-7.51)<.31) bind.y+=.051*smoothstep(.04,.23,abs(rest.x))*(1.-smoothstep(.23,.38,abs(rest.x)))*(1.-smoothstep(.04,.28,abs(rest.y-7.51)));
    float eyeY=hFemale?8.115:8.191;
    if(rest.z>1.3 && abs(rest.y-eyeY)<.18){
        float lid=(1.-smoothstep(.07,.18,abs(rest.y-eyeY)))*(1.-smoothstep(.12,.19,abs(abs(rest.x)-.305)));
        bind.y=mix(bind.y,eyeY-.016,hBlink*lid);
        bind.z+=.039*hBlink*lid;
    }
    vec3 world=(m*vec4(bind,1.)).xyz;
    if(hExercise==1 && hLimbs.z>.1){
        float fingers=smoothstep(.595,.687,world.z);
        world.y=mix(world.y,.011+(world.y-.018)*.48,fingers);
        world.y=max(.001,world.y);
    }
    hShade=vec2(hOcc,world.y);
    hPos=world;
    hNormalM=transpose(inverse(mat3(m)));
}
`;

const fragmentHead=`
${hairline}
uniform bool hFemale;
uniform int hExercise;
uniform float hExertion, hPulse;
uniform int hHighlights;
uniform sampler2D hJersey;
varying vec3 hRest;
varying vec4 hLimbs;
varying vec2 hShade;
float hRough;
vec3 hGlow;
float hBelly(vec2 q){
    float r=dot(q,q);
    return (1.-smoothstep(.88,1.,r))*(.52+.48*sqrt(max(0.,1.-r)));
}
float hSpindle(float x,float y,float width,float height){
    return hBelly(vec2(x/width,y/height));
}
vec3 hLinear(vec3 c){ return pow(max(c,vec3(0.)),vec3(2.2)); }
`;

// Replaces the material's flat colour: albedo, roughness and muscle emission per fragment.
const colourBlock=`
{
    vec3 n=normalize(vNormal);
    float x=abs(hRest.x),y=hRest.y,z=hRest.z;
    bool female=hFemale;
    vec3 navy=vec3(.105,.092,.202),violet=vec3(.41,.19,.91),mint=vec3(.22,.96,.78);
    vec3 skin=female?vec3(.86,.64,.54):vec3(.70,.48,.38);
    vec3 hairTone=vec3(.115,.065,.067);
    vec3 base=skin;
    float skinMask=1.;
    float hairMask=0.;
    float lipGloss=0.;
    float primary=0.,secondary=0.;
    bool arm=hLimbs.y>.25;
    if((hExercise!=1 && hLimbs.z>.59)||hLimbs.w>.25||y<-7.18) {
        discard;
    } else if(arm){
        float d=distance(vec3(x,y,z),vec3(1.88,5.82,.21));
        if(d<(female?1.19:1.55)){
            skinMask=0.;
            base=mix(violet,navy,.28);
            if(d>(female?1.07:1.41))base=d>(female?1.14:1.49)?mint:navy;
        }
        if(hExercise!=1&&(hLimbs.z>.32||x>4.61)){base=navy;skinMask=0.;}
        float wrist=distance(vec3(x,y,z),vec3(3.553,3.899,.192));
        if(wrist>2.32&&wrist<2.45&&x>4.)base=mint;
    } else if(y>=6.31+.47*abs(x) && x<1.02){
        float scalp=hHair(hRest);
        // Strands: fine combed streaks with a few lighter fibres, darker at the roots.
        float comb=sin(140.*x+38.*z+11.*y+5.*sin(16.*x+3.*z));
        float fibre=smoothstep(.65,1.,sin(310.*x+70.*z+9.*y));
        vec3 hairCol=hairTone*(.82+.18*comb)+vec3(.06,.04,.03)*fibre;
        hairCol*=mix(.75,1.,smoothstep(0.,.25,scalp));
        // Skin: warm cheeks and nose, cooler jaw, subtle mottling so it never reads as plastic.
        float mottle=.5+.5*sin(3.1*x+2.3*y+1.7*z)*sin(2.6*y-3.4*z);
        vec3 face=skin*(.97+.05*mottle);
        face=mix(face,face*vec3(1.04,.9,.86),.55*hSpindle(x-.42,y-7.86,.30,.24)*step(1.,z));
        face=mix(face,face*vec3(1.05,.88,.84),.45*hSpindle(x,y-7.86,.13,.28)*step(1.5,z));
        face=mix(face,face*vec3(.93,.95,1.),.35*smoothstep(7.6,7.15,y));
        base=mix(face,hairCol,scalp);
        skinMask=1.-scalp;
        hairMask=scalp;
        if(z>1.1 && x<.67){
            vec2 eye=vec2(x-.302,y-(female?8.115:8.19));
            eye.y-=.095*eye.x;
            // Brows: tapered, built from short hairs rather than a painted bar.
            float brow=.188-.037*pow(abs((eye.x-.035)/.195),1.6);
            float browMask=hSpindle(eye.x+.01,eye.y-brow,.205,female?.026:.034);
            browMask*=.55+.45*smoothstep(-.2,.8,sin(eye.x*260.+eye.y*90.));
            browMask*=smoothstep(-.21,-.08,eye.x)*.85+.15;
            base=mix(base,hairTone*1.05,browMask*(female?.8:.9));
            // Lid crease and soft under-eye shadow give the eyes depth.
            base=mix(base,base*vec3(.78,.68,.66),.55*hSpindle(eye.x,eye.y-.095,.19,.045));
            base=mix(base,base*vec3(.86,.78,.8),.35*hSpindle(eye.x,eye.y+.085,.17,.05));
            float lid=eye.y-.043+.043*pow(eye.x/.144,2.);
            base=mix(base,hairTone*.8,.85*hSpindle(eye.x+.006,lid,.155,female?.017:.012));
            // Lips: gentle colour, darker parting line, no hard outline.
            float lip=y-(female?7.504:7.54)-.012*pow(x/.243,2.);
            float mouth=hSpindle(x,lip,.225,female?.066:.056);
            vec3 lipTone=female?vec3(.70,.36,.34):vec3(.58,.31,.27);
            base=mix(base,lipTone*.92,mouth*.8);
            base=mix(base,vec3(.30,.12,.10),.55*hSpindle(x,lip,.2,.011));
            if(!female)base=mix(base,base*vec3(.82,.8,.82),.2*(1.-smoothstep(7.21,7.53+.42*x,y)));
            lipGloss=mouth;
        }
    } else if(y>2.18){
        skinMask=0.;
        base=mix(navy,violet,smoothstep(2.06,5.91,y));
        if(female){
            float panel=abs(x-1.21+.13*sin(y*1.52));
            base=mix(vec3(.17,.10,.41),violet,.14+.86*smoothstep(2.3,5.5,y));
            if(panel<.048)base=vec3(.59,.43,.98);
            if(y<2.66)base=navy;
        }
        if(x>1.36+.14*(y-3.)) base=navy;
        if(y<2.27)base=violet;
    } else if(y>-.77||female){
        skinMask=0.;
        base=navy;
        if(y>1.93)base=vec3(.065,.055,.145);
        if(female){
            float line=abs(z-.10-.13*cos(y*1.35));
            base=mix(navy,vec3(.22,.15,.39),smoothstep(.11,.64,-z));
            if(x>1.36&&line<.076) base=line<.024?mint:violet;
            if(y< -6.61)base=mint;
        }else if(y<-.64||x>1.63&&abs(z-.34)<.085)base=violet;
    } else {
        if(y< -6.23)base=y< -6.55?navy:violet;
    }
    if(!arm&&y>2.24&&y<4.96){
        float fold=y*16.+3.*sin(2.5*x+1.6*y)+2.4*hExertion*x;
        float strength=(1.-smoothstep(2.5,4.96,y))*(.03+.043*hExertion);
        base*=1.+strength*(sin(fold)+.55*sin(fold*1.52));
    }
    float fibers=0.;
    if(hExercise==0 && !arm){
        float t=(.96-y)/3.96;
        float lateral=x-(1.01+.48*t);
        float forward=z-(.22+.1*t);
        float a=atan(lateral,forward+.001);
        float center=hSpindle(a-.06+.33*t,t-.46,.425,.465);
        float outer=hSpindle(a-.93+.55*t,t-.48,.55,.44);
        float inner=hSpindle(a+.46+.31*t,t-.67,.38,.32);
        float split=min(abs(a-.51+.43*t),abs(a+.23+.32*t));
        primary=max(center,max(inner,outer))*(.21+.79*smoothstep(.008,.066,split));
        fibers=a*29.+t*5.+sin(t*3.)*2.;
        float glute=hSpindle(x-.91-.22*(y-.74),y-.84,.87,.96)*smoothstep(.14,.66,-z+.17);
        float back=hSpindle(lateral+.02,y+1.4,.63,1.42)*smoothstep(.03,.37,-z);
        float calf=hSpindle(x-1.6,y+4.57,.51,1.13)*smoothstep(.06,.46,-z);
        float lumbar=hSpindle(x-.35,y-2.45,.24,.94)*smoothstep(.1,.45,-z);
        secondary=max(max(glute,back),max(calf,lumbar));
        if(secondary>primary) fibers=glute>0.?atan(y-.36,x+.33)*30.:lateral*37.+y*1.6;
    }
    if(arm && hExercise!=0){
        vec2 delta=vec2(x-1.88,y-5.815);
        float along=dot(delta,vec2(.657,-.754));
        float across=dot(delta,vec2(.754,.657));
        float deltoid=hSpindle(across-.22,along-.14,.51,.95);
        float biceps=hSpindle(across+.055,along-1.38,.47,.91)*smoothstep(.12,.48,z);
        float triceps=hSpindle(across-.085,along-1.5,.51,.91)*smoothstep(-.31,.04,-z);
        secondary=hExercise==1?max(deltoid,triceps):biceps;
        fibers=deltoid>.25&&hExercise==1?atan(across-.23,1.56-along)*35.:across*29.+sin(along*2.);
    }
    if(!arm && hExercise==1){
        float t=(x-.065)/1.69;
        float h=(y-5.03-.32*t*t)/(.72-.31*clamp(t,0.,1.));
        float edge=pow(abs(2.*t-1.),3.6)+pow(abs(h),2.6);
        primary=(1.-smoothstep(.84,1.,edge))*smoothstep(.39,.89,z)*(1.-.39*clamp(edge,0.,1.));
        fibers=atan(y-5.43,1.92-x)*30.;
    }
    if(!arm && hExercise==2){
        float t=(y-2.48)/2.93;
        float span=.78*pow(max(0.,sin(3.14159*clamp(t,0.,1.))),.72);
        float ray=x-(.45+1.03*t);
        primary=step(0.,t)*step(t,1.)*(1.-smoothstep(span-.09,span+.01,abs(ray)))*smoothstep(.05,.52,.28-z);
        primary*=1.-.42*pow(clamp(abs(ray)/max(.01,span),0.,1.),1.8);
        float trap=hSpindle(x-.435-.42*(y-5.05),y-5.04,.32,.61);
        float scapula=hSpindle(x-.72+.59*(y-5.18),y-5.23,.29,.39);
        trap=max(trap,.88*scapula)*smoothstep(.045,.108,x);
        secondary=trap*smoothstep(.04,.5,-z)*(1.-primary);
        fibers=secondary>.05?(y-.41*x)*29.:ray*25.+t*t*8.;
    }
    // Bit 0 selects the primary muscles, bit 1 the assisting muscles.
    if(hHighlights==0||hHighlights==2)primary=0.;
    if(hHighlights<2)secondary=0.;
    float mask=max(primary,secondary);
    float mainGroup=step(secondary,primary);
    float strandVisibility=1.-smoothstep(.42,1.52,fwidth(fibers));
    float feather=clamp(.65*fwidth(mask),.075,.28);
    float coverage=smoothstep(.32-feather,.32+feather,mask);
    float outline=smoothstep(.025,.25,mask)*(1.-smoothstep(.28,.6,mask));
    float light=max(0.,dot(n,normalize(vec3(-.6,.89,.53))));
    vec3 deepColour=mix(vec3(.0,.42,.52),vec3(.70,.07,.05),mainGroup);
    vec3 midColour=mix(vec3(.10,.89,.87),vec3(1.,.345,.21),mainGroup);
    vec3 highColour=mix(vec3(.62,1.,.97),vec3(1.,.74,.48),mainGroup);
    float strand=cos(fibers*2.+.49*sin(fibers*.51))*.5+.5;
    float relief=.55*mask+.16*light+.25+(.35-strand*strand)*.26*strandVisibility;
    vec3 muscle=mix(deepColour,midColour,smoothstep(.17,.79,relief));
    muscle=mix(muscle,highColour,.5*smoothstep(.74,1.1,relief));
    vec3 c=mix(base,muscle,coverage);
    c=mix(c,vec3(.058,.041,.107),outline*.55);
    // Jersey print in rest coordinates; the back mirrors U so the lettering stays legible.
    float front=step(.24,z);
    float width=female?2.16:2.28;
    vec2 uv=vec2(.5+mix(-hRest.x,hRest.x,front)/width,.5+(5.975-y)/(width*.297));
    float printMask=0.;
    if(!arm && abs(uv.x-.5)<.5 && abs(uv.y-.5)<.5){
        vec4 ink=texture(hJersey,uv);
        c=c*(1.-ink.a)+ink.rgb;
        printMask=ink.a;
    }
    float occlusion=hShade.x;
    c*=1.-.32*occlusion;
    c*=.8+.2*smoothstep(0.,.16,hShade.y);
    diffuseColor.rgb=hLinear(c);
    // Fabric is matte, skin has a soft sheen, muscles and the printed logo a light gloss.
    float tZone=hSpindle(x,y-8.05,.32,.6)*step(1.3,z);
    hRough=mix(.78,.56-.1*tZone,skinMask);
    hRough=mix(hRough,.62,hairMask);
    hRough=mix(hRough,.36,coverage);
    hRough=mix(hRough,.45,printMask);
    hRough=mix(hRough,.3,lipGloss*skinMask);
    // Muscles glow from within; the glow follows the effort of the repetition.
    float fresnel=pow(1.-max(0.,n.z),2.2);
    float energy=(.3+.35*hExertion+.08*hPulse)*(1.-.35*occlusion);
    hGlow=hLinear(midColour)*coverage*(energy+.85*fresnel*(.45+.55*hExertion))*(.55+.45*strand*strandVisibility);
    // Light scattered under the skin: a warm lift on the shadow side and at the silhouette.
    hGlow+=skinMask*(1.-coverage)*hLinear(c*vec3(1.,.62,.5))*(.04*(1.-light)+.05*fresnel);
}
`;

function patch(material,uniforms,lit){
    material.onBeforeCompile=shader=>{
        Object.assign(shader.uniforms,uniforms);
        shader.vertexShader=shader.vertexShader
            .replace('#include <common>','#include <common>\n'+vertexHead);
        if(lit){
            shader.vertexShader=shader.vertexShader
                .replace('#include <beginnormal_vertex>','hSkin();\nvec3 objectNormal=normalize(hNormalM*normal);')
                .replace('#include <begin_vertex>','vec3 transformed=hPos;');
            shader.fragmentShader=shader.fragmentShader
                .replace('#include <common>','#include <common>\n'+fragmentHead)
                .replace('#include <color_fragment>',colourBlock)
                .replace('#include <roughnessmap_fragment>','float roughnessFactor=hRough;')
                .replace('#include <emissivemap_fragment>','totalEmissiveRadiance=hGlow;');
        }else{
            shader.vertexShader=shader.vertexShader
                .replace('#include <begin_vertex>','hSkin();\nvec3 transformed=hPos;');
        }
    };
    material.customProgramCacheKey=()=>lit?'hantly-body':'hantly-body-depth';
}

// trainer.bin: uint32 vertex count, 18-byte vertices, uint16 indices.
// Vertex: int16 position×3, int8 normal×3, uint8 occlusion, uint8 ids×4, uint8 weights×4.
function decode(data){
    const view=new DataView(data);
    const count=view.getUint32(0,true);
    const position=new Float32Array(count*3), normal=new Float32Array(count*3);
    const occlusion=new Float32Array(count), ids=new Float32Array(count*4), weights=new Float32Array(count*4);
    for(let i=0;i<count;i++){
        const o=4+i*18;
        for(let k=0;k<3;k++){
            position[i*3+k]=view.getInt16(o+k*2,true)/3000;
            normal[i*3+k]=Math.max(-1,view.getInt8(o+6+k)/127);
        }
        occlusion[i]=view.getUint8(o+9)/255;
        for(let k=0;k<4;k++){
            ids[i*4+k]=view.getUint8(o+10+k);
            weights[i*4+k]=view.getUint8(o+14+k)/255;
        }
    }
    const geometry=new BufferGeometry();
    geometry.setAttribute('position',new BufferAttribute(position,3));
    geometry.setAttribute('normal',new BufferAttribute(normal,3));
    geometry.setAttribute('hOcc',new BufferAttribute(occlusion,1));
    geometry.setAttribute('hIds',new BufferAttribute(ids,4));
    geometry.setAttribute('hWts',new BufferAttribute(weights,4));
    geometry.setIndex(new BufferAttribute(new Uint16Array(data,4+count*18,(data.byteLength-4-count*18)>>1),1));
    return geometry;
}

export function createBody(data,jersey){
    const joints=Array.from({length:14},()=>new Matrix4());
    const uniforms={
        hJoints:{value:joints}, hBreath:{value:0}, hBlink:{value:0}, hFemale:{value:false},
        hExercise:{value:0}, hExertion:{value:0}, hPulse:{value:0}, hHighlights:{value:3}, hJersey:{value:jersey}
    };
    const material=new MeshPhysicalMaterial({roughness:.6,metalness:0,specularIntensity:.55,clearcoat:.08,clearcoatRoughness:.5,emissive:0xffffff});
    patch(material,uniforms,true);
    const depth=new MeshDepthMaterial({depthPacking:RGBADepthPacking});
    patch(depth,uniforms,false);
    const geometry=decode(data);
    const mesh=new Mesh(geometry,material);
    mesh.customDepthMaterial=depth;
    mesh.castShadow=true;
    mesh.receiveShadow=true;
    mesh.frustumCulled=false;
    return {
        mesh,
        update(p,highlights,time){
            const m=bones(p);
            for(let i=0;i<14;i++)joints[i].fromArray(m,i*16);
            uniforms.hBreath.value=p.breath;
            uniforms.hBlink.value=p.blink;
            uniforms.hFemale.value=!!p.female;
            uniforms.hExercise.value=p.push?1:p.squat?0:2;
            uniforms.hExertion.value=p.u;
            uniforms.hPulse.value=.5+.5*Math.sin(time*2.4);
            uniforms.hHighlights.value=highlights;
        },
        setJersey(texture){uniforms.hJersey.value=texture;},
        dispose(){geometry.dispose();material.dispose();depth.dispose();}
    };
}

// The shirt print starts as a transparent 1×1 canvas so the kit renders before the logo loads.
export function jerseyTexture(image){
    const canvas=image||Object.assign(document.createElement('canvas'),{width:1,height:1});
    const texture=new CanvasTexture(canvas);
    texture.premultiplyAlpha=true;
    texture.flipY=false;
    texture.anisotropy=4;
    return texture;
}
