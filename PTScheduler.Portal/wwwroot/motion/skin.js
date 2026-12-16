import {add,sub,mul,unit,cross} from './athlete.js';

const X=[1,0,0], Y=[0,1,0], Z=[0,0,1];
const axes=(along,side)=>{
    const y=unit(along), z=unit(cross(side,y)), x=cross(y,z);
    return [x,y,z];
};
function transform(from,to,bind,current,scale) {
    const m=[];
    for(let i=0;i<3;i++){
        for(let j=0;j<3;j++){
            let n=0;
            for(let k=0;k<3;k++) n+=bind[k][i]*current[k][j]*scale[k];
            m.push(n);
        }
        m.push(0);
    }
    for(let i=0;i<3;i++)m.push(to[i]-m[i]*from[0]-m[4+i]*from[1]-m[8+i]*from[2]);
    m.push(1);
    return m;
}
function segment(a,b,p,q,restPole,pole,w) {
    const rest=sub(b,a), live=sub(q,p);
    return transform(a,p,axes(rest,restPole),axes(live,pole),[w,Math.hypot(...live)/Math.hypot(...rest),w]);
}
export function headFrame(p){
    const angle=p.tilt*(p.squat?.37:p.push?.88:.51);
    const up=[0,Math.cos(angle),Math.sin(angle)];
    const front=cross(X,up);
    return {up,front,origin:p.body(0,p.female?.695:.677,.012)};
}
export function bones(p) {
    const {up,front,body,tilt,sides,push,squat}=p;
    const head=headFrame(p);
    const waist=p.female?.094:.107;
    const headScale=p.female?.097:.095;
    const matrices=[
        transform([0,1.152,-.038],p.hip,[X,Y,Z],[X,up,front],[waist,.116,p.female?.096:.10]),
        transform([0,7.089,.191],head.origin,[X,Y,Z],axes(head.up,X),[headScale,headScale,headScale])
    ];
    for(const {s,hip,knee,ankle,shoulder,elbow,wrist} of sides){
        const off=s>0?2:8;
        const h=[1.098*s,1.152,-.038],k=[1.525*s,-3.109,.307],a=[1.964*s,-7.458,.189];
        matrices[off]=segment(h,k,hip,knee,X,X,.106);
        matrices[off+1]=segment(k,a,knee,ankle,X,X,.101);
        const toe=push?[0,-.989,-.15]:squat?[s*.23,0,.973]:[0,-.57,.82];
        const right=unit(cross(Y,toe));
        matrices[off+2]=transform(a,ankle,[X,Y,Z],[right,cross(toe,right),toe],[.094,.095,.092]);
        const sh=[1.882*s,5.815,.214],el=[3.553*s,3.899,.192],wr=[4.882*s,2.634,2.068];
        const axis=cross(sub(el,sh),sub(wr,el)),hinge=cross(sub(elbow,shoulder),sub(wrist,elbow));
        matrices[off+3]=segment(sh,el,shoulder,elbow,axis,hinge,p.female?.098:.107);
        matrices[off+4]=segment(el,wr,elbow,wrist,axis,hinge,p.female?.097:.103);
        // Align the palm plane, not the forearm, with the ground.
        const palm=push?[s*.07,-.12,1]:[s*.04,1,.05];
        const bind=push?axes([s*.47,-.92,.98],[.68,-s*.44,-s*.77]):
            axes([s*.57,-.77,1.05],[.8,s*.44,-s*.22]);
        matrices[off+5]=transform(wr,push?add(wrist,[0,-.033,0]):wrist,
            bind,axes(palm,X),[.096,push?.099:.049,push?.078:.1]);
    }
    return new Float32Array(matrices.flat());
}

const hairline=`
float hair(vec3 r){
    float x=abs(r.x);
    if(x>.705 && r.y<8.39 && r.z>.12)return 0.;
    float line=7.34+1.49*smoothstep(-.30,1.49,r.z)-.39*x*x+.06*sin(r.x*6.);
    line+=.36*smoothstep(.55,.79,x)*(1.-smoothstep(.42,.93,r.z));
    return smoothstep(-.025,.035,r.y-line);
}
`;
const vs=`
${hairline}
attribute vec3 pos,normal;
attribute float occlusion;
uniform float breath;
uniform float blink;
attribute vec4 weights, ids;
uniform mat4 joints[14];
uniform bool female;
uniform mat3 view;
uniform vec2 size;
uniform vec3 focus;
uniform mediump int exercise;
varying vec3 N, rest;
varying vec4 limbs;
varying vec2 shade;
void main(){
    vec4 w=weights/dot(weights,vec4(1.));
    mat4 m=joints[int(ids.x)]*w.x+joints[int(ids.y)]*w.y+joints[int(ids.z)]*w.z+joints[int(ids.w)]*w.w;
    vec4 groups=mod(ids-2.,6.);
    vec4 valid=step(vec4(2.),ids)*w;
    limbs=vec4(dot(valid,1.-step(vec4(2.),groups)),dot(valid,step(vec4(3.),groups)),dot(valid,step(vec4(5.),groups)),dot(valid,1.-step(vec4(1.),abs(groups-2.))));
    rest=pos/3000.;
    vec3 bind=rest;

    if(rest.y>2.26 && rest.y<6.45 && limbs.y<.15){
        float rib=sin(3.141593*(rest.y-2.26)/4.19);
        bind.z+=breath*.076*rib*max(normal.z,0.);
        bind.x*=1.+.014*rib*breath;
        bind.y+=.023*rib*breath;
    }
    if(rest.y < 2.3 && rest.y > -.82 && limbs.y < .1){
        bind.z+=normal.z*.058;
        bind.x+=normal.x*.045;
    }
    if(female){
        float jaw=smoothstep(6.91,7.27,rest.y)*(1.-smoothstep(7.43,8.05,rest.y));
        bind.x*=1.-.098*jaw;
        float neck=smoothstep(6.09,6.81,rest.y)*(1.-smoothstep(6.92,7.24,rest.y));
        bind.x*=1.-.12*neck;
        bind.z-=.042*smoothstep(1.45,1.71,rest.z)*jaw;
    }
    if(rest.y>7.){
        float volume=hair(rest)*smoothstep(7.05,8.55,rest.y);
        bind+=normal*volume*.135;
    }
    if(rest.z>1.3 && abs(rest.y-7.51)<.31) bind.y+=.051*smoothstep(.04,.23,abs(rest.x))*(1.-smoothstep(.23,.38,abs(rest.x)))*(1.-smoothstep(.04,.28,abs(rest.y-7.51)));
    // Close the upper and lower eyelids towards a common line.
    float eyeY=female?8.115:8.191;
    if(rest.z>1.3 && abs(rest.y-eyeY)<.18){
        float lid=(1.-smoothstep(.07,.18,abs(rest.y-eyeY)))*(1.-smoothstep(.12,.19,abs(abs(rest.x)-.305)));
        bind.y=mix(bind.y,eyeY-.016,blink*lid);
        bind.z+=.039*blink*lid;
    }
    vec3 world=(m*vec4(bind,1.)).xyz;
    if(exercise==1 && limbs.z>.1){
        float fingers=smoothstep(.595,.687,world.z);
        world.y=mix(world.y,.011+(world.y-.018)*.48,fingers);
        world.y=max(.001,world.y);
    }
    shade=vec2(occlusion,world.y);
    vec3 P=view*(world-focus);
    N=view*mat3(m)*normal;
    gl_Position=vec4(P.xy*2./size,-P.z*.22,1.);
}`;
const fs=`
precision highp float;
${hairline}
uniform bool female;
varying vec3 N,rest;
varying vec4 limbs;
varying vec2 shade;
uniform mediump int exercise;
uniform float exertion;
uniform int highlights;
// Computed in the bind pose so the contours travel with the mesh.
float belly(vec2 q){
    float r=dot(q,q);
    return (1.-smoothstep(.88,1.,r))*(.52+.48*sqrt(max(0.,1.-r)));
}
float spindle(float x,float y,float width,float height){
    return belly(vec2(x/width,y/height));
}
uniform sampler2D jersey;
void main(){
    vec3 n=normalize(N);
    float x=abs(rest.x),y=rest.y,z=rest.z;
    vec3 navy=vec3(.105,.092,.202),violet=vec3(.41,.19,.91),mint=vec3(.22,.96,.78);
    vec3 skin=female?vec3(.91,.635,.48):vec3(.74,.455,.32);
    vec3 hairTone=vec3(.115,.065,.067);
    vec3 base=skin;
    float skinMask=1.;
    float active=0.,secondary=0.;
    bool arm=limbs.y>.25;
    if((exercise!=1 && limbs.z>.59)||limbs.w>.25||y < -7.18) {
        discard;
    } else if(arm){
        float d=distance(vec3(x,y,z),vec3(1.88,5.82,.21));
        if(d<(female?1.19:1.55)){
            skinMask=0.;
            base=mix(violet,navy,.28);
            if(d>(female?1.07:1.41))base=d>(female?1.14:1.49)?mint:navy;
        }
        if(exercise!=1&&(limbs.z>.32||x>4.61)){base=navy;skinMask=0.;}
        float wrist=distance(vec3(x,y,z),vec3(3.553,3.899,.192));
        if(wrist>2.32&&wrist<2.45&&x>4.)base=mint;
    } else if(y>=6.31+.47*abs(x) && x<1.02){
        float scalp=hair(rest);
        float sweep=sin(103.*x+31.*z+20.*y+4.*sin(18.*x));
        base=mix(skin,hairTone+vec3(.036,.024,.021)*sweep,scalp);
        skinMask=1.-scalp;
        if(z>1.1 && x<.67){
            vec2 eye=vec2(x-.302,y-(female?8.115:8.19));
            eye.y-=.095*eye.x;

            float brow=.188-.037*pow(abs((eye.x-.035)/.195),1.6);
            float browMask=spindle(eye.x,eye.y-brow,.20,female?.024:.036);
            base=mix(base,hairTone,browMask);
            base=mix(base,vec3(.28,.11,.08),.29*spindle(eye.x,eye.y-.051,.206,.091));
            float lid=eye.y-.043+.043*pow(eye.x/.144,2.);
            base=mix(base,hairTone,spindle(eye.x,lid,.158,.016));
            float lip=y-(female?7.504:7.54)-.012*pow(x/.243,2.);
            float mouth=spindle(x,lip,.226,female?.066:.057);
            base=mix(base,female?vec3(.70,.27,.25):vec3(.49,.20,.16),mouth);
            base=mix(base,vec3(.24,.08,.063),spindle(x,lip,.223,.015));
            base=mix(base,vec3(.86,.39,.30),.22*spindle(x-.427,y-7.91,.176,.153));
            if(!female)base=mix(base,hairTone,.35*(1.-smoothstep(7.21,7.53+.42*x,y)));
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
        // Diagonal compression folds taper away towards the rib cage.
        float fold=y*16.+3.*sin(2.5*x+1.6*y)+2.4*exertion*x;
        float strength=(1.-smoothstep(2.5,4.96,y))*(.03+.043*exertion);
        base*=1.+strength*(sin(fold)+.55*sin(fold*1.52));
        n=normalize(n+vec3(0.,strength*cos(fold),0.));
    }
    float fibers=0.;
    if(exercise==0 && !arm){
        // Three visible quadriceps heads follow the angled femur.
        float t=(.96-y)/3.96;
        float lateral=x-(1.01+.48*t);
        float forward=z-(.22+.1*t);
        float a=atan(lateral,forward+.001);
        float center=spindle(a-.06+.33*t,t-.46,.425,.465);
        float outer=spindle(a-.93+.55*t,t-.48,.55,.44);
        float inner=spindle(a+.46+.31*t,t-.67,.38,.32);
        float split=min(abs(a-.51+.43*t),abs(a+.23+.32*t));
        active=max(center,max(inner,outer))*(.21+.79*smoothstep(.008,.066,split));
        fibers=a*29.+t*5.+sin(t*3.)*2.;
        float glute=spindle(x-.91-.22*(y-.74),y-.84,.87,.96)*smoothstep(.14,.66,-z+.17);
        float back=spindle(lateral+.02,y+1.4,.63,1.42)*smoothstep(.03,.37,-z);
        float calf=spindle(x-1.6,y+4.57,.51,1.13)*smoothstep(.06,.46,-z);
        float lumbar=spindle(x-.35,y-2.45,.24,.94)*smoothstep(.1,.45,-z);
        secondary=max(max(glute,back),max(calf,lumbar));
        if(secondary>active) fibers=glute>0.?atan(y-.36,x+.33)*30.:lateral*37.+y*1.6;
    }
    if(arm && exercise!=0){
        vec2 delta=vec2(x-1.88,y-5.815);
        float along=dot(delta,vec2(.657,-.754));
        float across=dot(delta,vec2(.754,.657));
        float deltoid=spindle(across-.22,along-.14,.51,.95);
        float biceps=spindle(across+.055,along-1.38,.47,.91)*smoothstep(.12,.48,z);
        float triceps=spindle(across-.085,along-1.5,.51,.91)*smoothstep(-.31,.04,-z);
        secondary=exercise==1?max(deltoid,triceps):biceps;
        fibers=deltoid>.25&&exercise==1?atan(across-.23,1.56-along)*35.:across*29.+sin(along*2.);
    }
    if(!arm && exercise==1){
        // Pectoral fan, narrower near the humerus, clear sternum gap.
        float t=(x-.065)/1.69;
        float h=(y-5.03-.32*t*t)/(.72-.31*clamp(t,0.,1.));
        float edge=pow(abs(2.*t-1.),3.6)+pow(abs(h),2.6);
        active=(1.-smoothstep(.84,1.,edge))*smoothstep(.39,.89,z)*(1.-.39*clamp(edge,0.,1.));
        fibers=atan(y-5.43,1.92-x)*30.;
    }
    if(!arm && exercise==2){
        float t=(y-2.48)/2.93;
        float span=.78*pow(max(0.,sin(3.14159*clamp(t,0.,1.))),.72);
        float ray=x-(.45+1.03*t);
        active=step(0.,t)*step(t,1.)*(1.-smoothstep(span-.09,span+.01,abs(ray)))*smoothstep(.05,.52,.28-z);
        active*=1.-.42*pow(clamp(abs(ray)/max(.01,span),0.,1.),1.8);
        float trap=spindle(x-.435-.42*(y-5.05),y-5.04,.32,.61);
        float scapula=spindle(x-.72+.59*(y-5.18),y-5.23,.29,.39);
        trap=max(trap,.88*scapula)*smoothstep(.045,.108,x);
        secondary=trap*smoothstep(.04,.5,-z)*(1.-active);
        fibers=secondary>.05?(y-.41*x)*29.:ray*25.+t*t*8.;
    }
    // Bit 0 selects the primary muscles, bit 1 the assisting muscles.
    if(highlights==0||highlights==2)active=0.;
    if(highlights<2)secondary=0.;
    float mask=max(active,secondary);
    float mainGroup=step(secondary,active);
    // Filter the fine strands at small sizes to avoid shimmer during rotation.
    float strandVisibility=1.;
    float feather=.16;
#ifdef FILTER_STRANDS
    strandVisibility=1.-smoothstep(.42,1.52,fwidth(fibers));
    feather=clamp(.65*fwidth(mask),.075,.28);
#endif
    float coverage=smoothstep(.32-feather,.32+feather,mask);
    float outline=smoothstep(.025,.25,mask)*(1.-smoothstep(.28,.6,mask));
    float light=max(0.,dot(n,normalize(vec3(-.6,.89,.53))));
    float rim=pow(1.-abs(n.z),3.);
    float sheen=pow(max(0.,dot(n,normalize(vec3(-.35,.42,1.)))),27.);
    float fill=max(0.,dot(n,normalize(vec3(.86,.32,.54))));
    float edge=max(0.,dot(n,normalize(vec3(.68,.53,-.68))));
    vec3 c=base*(.53+.46*light+.19*fill+.08*n.y);
    c+=vec3(.08,.063,.050)*sheen;
    c+=skinMask*vec3(.13,.065,.046)*(1.-light)*(.72+.28*fill);
    c+=rim*vec3(.15,.13,.245)+vec3(.23,.20,.41)*edge*edge;
    c*=1.-.56*shade.x;
    c*=.77+.23*smoothstep(0.,.16,shade.y);
    // Keep dark-side colours distinct from the kit. Use a dark keyline at
    // the boundary and a soft highlight over the belly of each muscle.
    vec3 shadowColour=mix(vec3(.005,.39,.49),vec3(.66,.062,.047),mainGroup);
    vec3 midColour=mix(vec3(.10,.89,.87),vec3(1.,.345,.21),mainGroup);
    vec3 highColour=mix(vec3(.60,1.,.96),vec3(1.,.72,.44),mainGroup);
    float strand=cos(fibers*2.+.49*sin(fibers*.51))*.5+.5;
    float relief=.51*mask+.22*light+.12*fill+.085*exertion-.12*shade.x;
    relief+=(.35-strand*strand)*.215*strandVisibility;
    vec3 muscle=mix(shadowColour,midColour,smoothstep(.17,.79,relief));
    muscle=mix(muscle,highColour,.57*smoothstep(.72,1.09,relief)+.14*sheen);
    c=mix(c,muscle,coverage);
    c=mix(c,vec3(.058,.041,.107),outline*.49);
    // Print in rest coordinates so the graphic follows the jersey, including
    // through a shoulder rotation. Reverse the back U axis for legible text.
    float front=step(.24,z);
    float width=female?2.16:2.28;
    vec2 uv=vec2(.5+mix(-rest.x,rest.x,front)/width,.5+(5.975-y)/(width*.297));
    vec4 ink=texture2D(jersey,uv);
    if(!arm && abs(uv.x-.5)<.5 && abs(uv.y-.5)<.5){
        c=c*(1.-ink.a)+ink.rgb*(.82+.18*light);
    }
    gl_FragColor=vec4(c,1.);
}`;

export function createSkin(gl,data){
    const program=gl.createProgram();
    function attach(type,src){
        const shader=gl.createShader(type);
        gl.shaderSource(shader,src);gl.compileShader(shader);
        if(!gl.getShaderParameter(shader,gl.COMPILE_STATUS))throw Error(gl.getShaderInfoLog(shader));
        gl.attachShader(program,shader);gl.deleteShader(shader);
    }
    attach(gl.VERTEX_SHADER,vs);
    const filter=gl.getExtension('OES_standard_derivatives')?
        '#extension GL_OES_standard_derivatives : enable\n#define FILTER_STRANDS\n':'';
    attach(gl.FRAGMENT_SHADER,filter+fs);
    gl.linkProgram(program);
    if(!gl.getProgramParameter(program,gl.LINK_STATUS))throw Error(gl.getProgramInfoLog(program));
    const count=new DataView(data).getUint32(0,true);
    const indices=new Uint16Array(data,4+count*18);
    const vertices=gl.createBuffer(),elements=gl.createBuffer();
    gl.bindBuffer(gl.ARRAY_BUFFER,vertices);
    gl.bufferData(gl.ARRAY_BUFFER,new Uint8Array(data,4,count*18),gl.STATIC_DRAW);
    gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER,elements);gl.bufferData(gl.ELEMENT_ARRAY_BUFFER,indices,gl.STATIC_DRAW);
    const u={};
    for(const k of ['joints[0]','view','size','focus','exercise','exertion','female','highlights','jersey','breath','blink'])u[k]=gl.getUniformLocation(program,k);
    const attrs=[['pos',3,gl.SHORT,false,0],['normal',3,gl.BYTE,true,6],['occlusion',1,gl.UNSIGNED_BYTE,true,9],['weights',4,gl.UNSIGNED_BYTE,true,14],['ids',4,gl.UNSIGNED_BYTE,false,10]];
    const locs=attrs.map(([key])=>gl.getAttribLocation(program,key));
    return {
        draw(p,view,w,h,focus,highlights){
            gl.useProgram(program);
            gl.bindBuffer(gl.ARRAY_BUFFER,vertices);gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER,elements);
            attrs.forEach(([,len,type,normalized,offset],i)=>{
                gl.enableVertexAttribArray(locs[i]);gl.vertexAttribPointer(locs[i],len,type,normalized,18,offset);
            });
            gl.uniformMatrix4fv(u['joints[0]'],false,bones(p));
            gl.uniformMatrix3fv(u.view,false,view);gl.uniform2f(u.size,w,h);gl.uniform3fv(u.focus,focus);
            gl.uniform1f(u.breath,p.breath);
            gl.uniform1f(u.blink,p.blink);
            gl.uniform1i(u.jersey,0);
            gl.uniform1i(u.highlights,highlights);
            gl.uniform1i(u.female,p.female?1:0);
            gl.uniform1i(u.exercise,p.push?1:p.squat?0:2);gl.uniform1f(u.exertion,p.u);
            gl.drawElements(gl.TRIANGLES,indices.length,gl.UNSIGNED_SHORT,0);
            locs.forEach(loc=>gl.disableVertexAttribArray(loc));
        },
        dispose(){gl.deleteProgram(program);gl.deleteBuffer(vertices);gl.deleteBuffer(elements);}
    };
}
