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
export function bones(p) {
    const {up,front,body,tilt,sides,push,squat}=p;
    const angle=tilt*(squat?.30:push?.93:.54);
    const headAxis=[0,Math.cos(angle),Math.sin(angle)];
    const matrices=[
        transform([0,1.152,-.038],p.hip,[X,Y,Z],[X,up,front],[.107,.116,.10]),
        transform([0,7.089,.191],body(0,.677,.022),[X,Y,Z],axes(headAxis,X),[.095,.095,.095])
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
        matrices[off+3]=segment(sh,el,shoulder,elbow,axis,hinge,.107);
        matrices[off+4]=segment(el,wr,elbow,wrist,axis,hinge,.103);
        const palm=push?[s*.07,-.095,1]:[s*.04,1,.05];
        matrices[off+5]=transform(wr,push?add(wrist,[0,-.026,0]):wrist,
            axes([s*.57,-.77,1.05],[.8,s*.44,-s*.22]),axes(palm,X),[.096,push?.099:.049,.1]);
    }
    return new Float32Array(matrices.flat());
}

const vs=`
attribute vec3 pos,normal;
attribute vec4 weights, ids;
uniform mat4 joints[14];
uniform mat3 view;
uniform vec2 size;
uniform float focus;
uniform mediump int exercise;
varying vec3 N, rest;
varying vec4 limbs;
void main(){
    vec4 w=weights/dot(weights,vec4(1.));
    mat4 m=joints[int(ids.x)]*w.x+joints[int(ids.y)]*w.y+joints[int(ids.z)]*w.z+joints[int(ids.w)]*w.w;
    vec4 groups=mod(ids-2.,6.);
    vec4 valid=step(vec4(2.),ids)*w;
    limbs=vec4(dot(valid,1.-step(vec4(2.),groups)),dot(valid,step(vec4(3.),groups)),dot(valid,step(vec4(5.),groups)),dot(valid,1.-step(vec4(1.),abs(groups-2.))));
    rest=pos/3000.;
    vec3 bind=rest;
    if(exercise==1 && limbs.z>.6) {
        bind.y+=.14*max(0.,rest.z-2.95);
    }
    if(rest.y < 2.3 && rest.y > -.82 && limbs.y < .1){
        bind.z+=normal.z*.058;
        bind.x+=normal.x*.045;
    }
    if(limbs.z>.1 && exercise!=1){
        float curl=max(0.,rest.z-2.84);
        bind.z-=curl*1.65;
        bind.x-=sign(bind.x)*curl*.72;
        bind.y+=curl*.12;
    }
    vec3 P=view*((m*vec4(bind,1.)).xyz-vec3(0.,focus,0.));
    N=view*mat3(m)*normal;
    gl_Position=vec4(P.xy*2./size,-P.z*.22,1.);
}`;
const fs=`
precision highp float;
varying vec3 N,rest;
varying vec4 limbs;
uniform mediump int exercise;
uniform float exertion;
float band(float x,float low,float high){return smoothstep(low,low+.02,x)*(1.-smoothstep(high-.02,high,x));}
float logo(vec2 pt){
    float x=abs(pt.x);
    float h=x<.09?.165:x<.19?.235:.125;
    float dx=mod(pt.x+.05,.10)-.05;
    return (1.-smoothstep(.032,.045,length(vec2(dx,max(0.,abs(pt.y)-h)))))*step(x,.248);
}
void main(){
    vec3 n=normalize(N);
    float x=abs(rest.x),y=rest.y,z=rest.z;
    vec3 navy=vec3(.105,.092,.202),violet=vec3(.41,.19,.91),mint=vec3(.22,.96,.78);
    vec3 base=vec3(.84,.90,1.);
    float active=0.,secondary=0.;
    bool arm=limbs.y>.25;
    if(limbs.w>.25||y < -7.18) {
        discard;
    } else if(arm){
        float d=distance(vec3(x,y,z),vec3(1.88,5.82,.21));
        if(d<1.6){
            base=mix(violet,navy,.28);
            if(d>1.41)base=d>1.52?mint:navy;
        }
        if(limbs.z>.32||x>4.61) base=vec3(.32,.23,.55);
        float wrist=distance(vec3(x,y,z),vec3(3.553,3.899,.192));
        if(wrist>2.32&&wrist<2.45&&x>4.)base=mint;
        if(exercise==1)secondary=band(d,.15,2.35);
        if(exercise==2)secondary=band(d,1.05,2.38)*smoothstep(-.4,.4,z);
    } else if(y>=6.38+.32*abs(x) && x<1.02){
        float cap=8.21+.53*z-.21*x;
        if(y>cap)base=navy;
        if(y>cap+.06&&y<cap+.22)base=violet;
    } else if(y>2.18){
        base=mix(navy,violet,clamp((y-1.85)*.225,0.,1.));
        if(x>1.36+.14*(y-3.)) base=navy;
        if(y<2.27)base=violet;
        if(exercise==1)active=band(y,4.0,5.62)*smoothstep(.32,.83,z)*smoothstep(.02,.2,x);
        if(exercise==2)active=band(y,2.85+.30*x,5.45)*smoothstep(.28,.92,x)*smoothstep(.12,.68,-z);
        if(z>.75&&logo(vec2(rest.x-.77,y-5.06))>.5)base=vec3(1.);
        if(z<-.37&&logo(vec2(rest.x,y-5.54)*.82)>.5)base=vec3(1.);
    } else if(y>-.77){
        base=navy;
        if(y>1.93)base=vec3(.065,.055,.145);
        if(y<-.64||x>1.63&&abs(z-.34)<.085)base=violet;
        if(exercise==0)secondary=smoothstep(.36,.86,-z)*band(y,-.28,1.69);
    } else {
        if(y< -6.23)base=y< -6.55?navy:violet;
        if(exercise==0){
            active=band(y,-2.97,-.79)*smoothstep(.25,.68,z);
            secondary=band(y,-5.85,-.8)*smoothstep(.18,.58,-z);
        }
    }
    vec3 tint=exercise==0?mint:exercise==1?vec3(1.,.26,.46):vec3(.86,.64,1.);
    base=mix(base,vec3(.70,.56,1.),secondary*.70);
    base=mix(base,tint,active*(.72+.28*exertion));
    float light=max(0.,dot(n,normalize(vec3(-.6,.89,.53))));
    float rim=pow(1.-abs(n.z),3.);
    float sheen=pow(max(0.,dot(n,normalize(vec3(-.35,.42,1.)))),27.);
    vec3 c=base*(.54+.52*light+.09*n.y)+vec3(.11,.12,.17)*sheen;
    c+=rim*vec3(.22,.18,.38)+vec3(.19,.16,.34)*max(0.,dot(n,normalize(vec3(.8,.5,-.4))));
    c+=active*tint*.13;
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
    attach(gl.VERTEX_SHADER,vs);attach(gl.FRAGMENT_SHADER,fs);
    gl.linkProgram(program);
    if(!gl.getProgramParameter(program,gl.LINK_STATUS))throw Error(gl.getProgramInfoLog(program));
    const count=new DataView(data).getUint32(0,true);
    const indices=new Uint16Array(data,4+count*18);
    const vertices=gl.createBuffer(),elements=gl.createBuffer();
    gl.bindBuffer(gl.ARRAY_BUFFER,vertices);
    gl.bufferData(gl.ARRAY_BUFFER,new Uint8Array(data,4,count*18),gl.STATIC_DRAW);
    gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER,elements);gl.bufferData(gl.ELEMENT_ARRAY_BUFFER,indices,gl.STATIC_DRAW);
    const u={};
    for(const k of ['joints[0]','view','size','focus','exercise','exertion'])u[k]=gl.getUniformLocation(program,k);
    const attrs=[['pos',3,gl.SHORT,false,0],['normal',3,gl.BYTE,true,6],['weights',4,gl.UNSIGNED_BYTE,true,14],['ids',4,gl.UNSIGNED_BYTE,false,10]];
    const locs=attrs.map(([key])=>gl.getAttribLocation(program,key));
    return {
        draw(p,view,w,h,focus){
            gl.useProgram(program);
            gl.bindBuffer(gl.ARRAY_BUFFER,vertices);gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER,elements);
            attrs.forEach(([,len,type,normalized,offset],i)=>{
                gl.enableVertexAttribArray(locs[i]);gl.vertexAttribPointer(locs[i],len,type,normalized,18,offset);
            });
            gl.uniformMatrix4fv(u['joints[0]'],false,bones(p));
            gl.uniformMatrix3fv(u.view,false,view);gl.uniform2f(u.size,w,h);gl.uniform1f(u.focus,focus);
            gl.uniform1i(u.exercise,p.push?1:p.squat?0:2);gl.uniform1f(u.exertion,p.u);
            gl.drawElements(gl.TRIANGLES,indices.length,gl.UNSIGNED_SHORT,0);
            locs.forEach(loc=>gl.disableVertexAttribArray(loc));
        },
        dispose(){gl.deleteProgram(program);gl.deleteBuffer(vertices);gl.deleteBuffer(elements);}
    };
}