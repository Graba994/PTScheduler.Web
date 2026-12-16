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
        // Align the palm plane, not the forearm, with the ground.
        const palm=push?[s*.07,-.12,1]:[s*.04,1,.05];
        const bind=push?axes([s*.47,-.92,.98],[.68,-s*.44,-s*.77]):
            axes([s*.57,-.77,1.05],[.8,s*.44,-s*.22]);
        matrices[off+5]=transform(wr,push?add(wrist,[0,-.033,0]):wrist,
            bind,axes(palm,X),[.096,push?.099:.049,push?.078:.1]);
    }
    return new Float32Array(matrices.flat());
}

const vs=`
attribute vec3 pos,normal;
attribute vec4 weights, ids;
uniform mat4 joints[14];
uniform mat3 view;
uniform vec2 size;
uniform vec3 focus;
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

    if(rest.y < 2.3 && rest.y > -.82 && limbs.y < .1){
        bind.z+=normal.z*.058;
        bind.x+=normal.x*.045;
    }
    vec3 world=(m*vec4(bind,1.)).xyz;
    if(exercise==1 && limbs.z>.1){
        float fingers=smoothstep(.595,.687,world.z);
        world.y=mix(world.y,.011+(world.y-.018)*.48,fingers);
        world.y=max(.001,world.y);
    }
    vec3 P=view*(world-focus);
    N=view*mat3(m)*normal;
    gl_Position=vec4(P.xy*2./size,-P.z*.22,1.);
}`;
const fs=`
precision highp float;
varying vec3 N,rest;
varying vec4 limbs;
uniform mediump int exercise;
uniform float exertion;
// Computed in the bind pose so the contours travel with the mesh.
float belly(vec2 q){
    float r=dot(q,q);
    return (1.-smoothstep(.88,1.,r))*(.74+.26*sqrt(max(0.,1.-r)));
}
float spindle(float x,float y,float width,float height){
    return belly(vec2(x/width,y/height));
}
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
    if((exercise!=1 && limbs.z>.59)||limbs.w>.25||y < -7.18) {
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
    } else if(y>=6.38+.32*abs(x) && x<1.02){
        float cap=8.21+.53*z-.21*x;
        if(y>cap)base=navy;
        if(y>cap+.06&&y<cap+.22)base=violet;
    } else if(y>2.18){
        base=mix(navy,violet,clamp((y-1.85)*.225,0.,1.));
        if(x>1.36+.14*(y-3.)) base=navy;
        if(y<2.27)base=violet;
        if(exercise==0&&z>.75&&logo(vec2(rest.x-.77,y-5.06))>.5)base=vec3(1.);
        if(exercise!=2&&z<-.37&&logo(vec2(rest.x,y-5.54)*.82)>.5)base=vec3(1.);
    } else if(y>-.77){
        base=navy;
        if(y>1.93)base=vec3(.065,.055,.145);
        if(y<-.64||x>1.63&&abs(z-.34)<.085)base=violet;
    } else {
        if(y< -6.23)base=y< -6.55?navy:violet;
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
    }
    if(arm && exercise!=0){
        vec2 delta=vec2(x-1.88,y-5.815);
        float along=dot(delta,vec2(.657,-.754));
        float across=dot(delta,vec2(.754,.657));
        float deltoid=spindle(across-.22,along-.14,.51,.95);
        float biceps=spindle(across+.055,along-1.38,.47,.91)*smoothstep(.12,.48,z);
        float triceps=spindle(across-.085,along-1.5,.51,.91)*smoothstep(-.31,.04,-z);
        secondary=exercise==1?max(deltoid,triceps):biceps;
        fibers=across*29.+sin(along*2.);
    }
    if(!arm && exercise==1){
        // Pectoral fan, narrower near the humerus, clear sternum gap.
        float t=(x-.065)/1.69;
        float h=(y-5.03-.32*t*t)/(.72-.31*clamp(t,0.,1.));
        float edge=pow(abs(2.*t-1.),3.6)+pow(abs(h),2.6);
        active=(1.-smoothstep(.86,1.,edge))*smoothstep(.39,.89,z);
        fibers=atan(y-5.43,1.92-x)*30.;
    }
    if(!arm && exercise==2){
        float t=(y-2.48)/2.93;
        float span=.78*pow(max(0.,sin(3.14159*clamp(t,0.,1.))),.72);
        float ray=x-(.45+1.03*t);
        active=step(0.,t)*step(t,1.)*(1.-smoothstep(span-.09,span+.01,abs(ray)))*smoothstep(.05,.52,.28-z);
        float trap=spindle(x-.39-.26*(y-5.15),y-5.27,.39,.87);
        secondary=trap*smoothstep(.04,.5,-z)*(1.-active);
        fibers=ray*25.+t*t*8.;
    }
    float mask=max(active,secondary);
    vec3 tint=mix(vec3(.64,.45,1.),vec3(1.,.24,.15),step(.01,active));
    float strand=pow(.5+.5*cos(fibers*2.),3.);
    vec3 muscle=tint*(.48+.38*mask+.24*exertion-.23*strand);
    base=mix(base*.85,muscle,smoothstep(.01,.48,mask));
    float light=max(0.,dot(n,normalize(vec3(-.6,.89,.53))));
    float rim=pow(1.-abs(n.z),3.);
    float sheen=pow(max(0.,dot(n,normalize(vec3(-.35,.42,1.)))),27.);
    vec3 c=base*(.54+.52*light+.09*n.y)+vec3(.11,.12,.17)*sheen;
    c+=rim*vec3(.22,.18,.38)+vec3(.19,.16,.34)*max(0.,dot(n,normalize(vec3(.8,.5,-.4))));
    c+=tint*mask*(.19+.08*exertion);
    c+=vec3(1.,.79,.65)*.31*smoothstep(.02,.31,mask)*(1.-smoothstep(.44,.81,mask));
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
            gl.uniformMatrix3fv(u.view,false,view);gl.uniform2f(u.size,w,h);gl.uniform3fv(u.focus,focus);
            gl.uniform1i(u.exercise,p.push?1:p.squat?0:2);gl.uniform1f(u.exertion,p.u);
            gl.drawElements(gl.TRIANGLES,indices.length,gl.UNSIGNED_SHORT,0);
            locs.forEach(loc=>gl.disableVertexAttribArray(loc));
        },
        dispose(){gl.deleteProgram(program);gl.deleteBuffer(vertices);gl.deleteBuffer(elements);}
    };
}
