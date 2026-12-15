import {athlete,exercises,unit,cross} from './athlete.js';

// Lathed anatomical segments. Each ring specifies height, width and depth at that height.
const shapes={
    shadow:[[0,0],[0,1]],
    tube:[[-.5,0],[-.5,.9],[-.46,1],[.46,1],[.5,.9],[.5,0]],
    head:[[-.5,0],[-.48,.46,.54,.34],[-.39,.68,.78,.17],[-.17,.92,.99],[.06,1,1],[.3,.97,.94],[.43,.68,.74],[.5,0]],
    torso:[[-.5,.48,.56],[-.4,.74,.85],[-.28,.70,.85],[-.18,.66,.82],[.02,.76,.92],[.18,.90,1],[.32,.99,.96],[.41,.94,.79],[.5,.29,.45]],
    thigh:[[-.5,.65],[-.36,.79],[-.22,.91],[.05,1],[.27,1.08],[.43,1.02],[.5,.77]],
    shorts:[[-.5,.91,.94],[-.27,.97,.97],[.12,1,1],[.4,.93,.91],[.5,.64,.65]],
    calf:[[-.5,.54],[-.29,.58],[-.06,.78],[.12,1],[.25,1.02],[.4,.85],[.5,.82]],
    upper:[[-.5,.73],[-.33,.87],[0,1.02],[.38,1.1],[.5,.8]],
    forearm:[[-.5,.62],[-.26,.69],[.04,.93],[.21,1.08],[.36,1.07],[.5,.84]],
    oval:Array.from({length:19},(_,i)=>[-.5*Math.cos(Math.PI*i/18),Math.sin(Math.PI*i/18)])
};
function surface(rings) {
    const data=[], indices=[], n=26;
    function point(i,j){
        const [h,w,d=w,offset=0]=rings[i], a=j*Math.PI*2/n;
        return [w*Math.cos(a),h,d*Math.sin(a)+offset];
    }
    const diff=(a,b)=>a.map((v,k)=>v-b[k]);
    rings.forEach((r,i)=>{
        for(let j=0;j<n;j++){
            const along=diff(point(Math.min(i+1,rings.length-1),j),point(Math.max(0,i-1),j));
            const tangent=diff(point(r[1]<.001?(i?i-1:1):i,j+1),point(r[1]<.001?(i?i-1:1):i,j-1));
            const normal=r[1]<.001?[0,i?1:-1,0]:unit(cross(along,tangent));
            data.push(...point(i,j),...normal);
            if(i){
                const k=i*n+j, l=i*n+(j+1)%n;
                indices.push(k-n,k,l,l,l-n,k-n);
            }
        }
    });
    return {data:new Float32Array(data),indices:new Uint16Array(indices)};
}

const vertex=`
attribute vec3 pos, normal;
uniform mat3 axes, view;
uniform vec3 scale, center;
uniform vec2 size;
varying vec3 N, localPos;
void main(){
    localPos=pos;
    vec3 P=view*(center+axes*(scale*pos));
    N=view*axes*(normal/scale);
    gl_Position=vec4(P.xy*2./size,-P.z*.22,1.);
}`;
const fragment=`
precision mediump float;
uniform vec3 color;
uniform bool shadow;
varying vec3 N, localPos;
void main(){
    if(shadow) {
        float a=.69*pow(max(0.,1.-length(localPos.xz)),1.6);
        gl_FragColor=vec4(0.,0.,.04*a,a);
        return;
    }
    vec3 n=normalize(N);
    vec3 l=normalize(vec3(-.6,.9,.55));
    float diff=max(dot(n,l),0.);
    float edge=pow(1.-max(0.,n.z),3.);
    float shine=pow(max(0.,dot(n,normalize(l+vec3(0,0,1)))),28.);
    vec3 c=color*(.66+.39*diff+.12*n.y)+vec3(.09,.10,.14)*shine;
    c+=edge*vec3(.22,.19,.36)+vec3(.19,.16,.34)*max(0.,dot(n,normalize(vec3(.8,.5,-.4))));
    gl_FragColor=vec4(c,1.);
}`;

export function createRenderer(canvas) {
    const gl=canvas.getContext('webgl',{alpha:true,antialias:true,premultipliedAlpha:true});
    if(!gl) return null;
    const program=gl.createProgram();
    function attach(type,source) {
        const shader=gl.createShader(type);
        gl.shaderSource(shader,source);
        gl.compileShader(shader);
        if(!gl.getShaderParameter(shader,gl.COMPILE_STATUS)) throw Error(gl.getShaderInfoLog(shader));
        gl.attachShader(program,shader);
        gl.deleteShader(shader);
    }
    attach(gl.VERTEX_SHADER,vertex);
    attach(gl.FRAGMENT_SHADER,fragment);
    gl.linkProgram(program);
    if(!gl.getProgramParameter(program,gl.LINK_STATUS)) throw Error(gl.getProgramInfoLog(program));
    gl.useProgram(program);
    const uniforms={};
    for(const k of ['axes','scale','view','size','center','color','shadow']) uniforms[k]=gl.getUniformLocation(program,k);
    const pos=gl.getAttribLocation(program,'pos'),normal=gl.getAttribLocation(program,'normal');
    gl.enableVertexAttribArray(pos);
    gl.enableVertexAttribArray(normal);
    gl.enable(gl.DEPTH_TEST);
    gl.blendFunc(gl.ONE,gl.ONE_MINUS_SRC_ALPHA);
    const models={};
    function buffer(type,data) {
        const b=gl.createBuffer();
        gl.bindBuffer(type,b);
        gl.bufferData(type,data,gl.STATIC_DRAW);
        return b;
    }
    for(const [name,rings] of Object.entries(shapes)){
        const {data,indices}=surface(rings);
        models[name]={v:buffer(gl.ARRAY_BUFFER,data),i:buffer(gl.ELEMENT_ARRAY_BUFFER,indices),count:indices.length};
    }
    let focus=0;
    function draw(type,center,axis,scale,color,face){
        const y=unit(axis);
        let x=cross(y,face);
        if(Math.hypot(...x)<.0001) x=cross(y,Math.abs(y[0])<.9?[1,0,0]:[0,1,0]);
        x=unit(x);
        const z=cross(x,y);
        const m=models[type];
        gl.bindBuffer(gl.ARRAY_BUFFER,m.v);
        gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER,m.i);
        gl.vertexAttribPointer(pos,3,gl.FLOAT,false,24,0);
        gl.vertexAttribPointer(normal,3,gl.FLOAT,false,24,12);
        gl.uniformMatrix3fv(uniforms.axes,false,[...x,...y,...z]);
        gl.uniform3fv(uniforms.scale,scale);
        gl.uniform3f(uniforms.center,center[0],center[1]-focus,center[2]);
        const rgb=parseInt(color.slice(1),16);
        gl.uniform3f(uniforms.color,(rgb>>16)/255,((rgb>>8)&255)/255,(rgb&255)/255);
        const shadow=type==='shadow';
        gl.uniform1i(uniforms.shadow,shadow?1:0);
        if(shadow){gl.depthMask(false);gl.enable(gl.BLEND);}
        gl.drawElements(gl.TRIANGLES,m.count,gl.UNSIGNED_SHORT,0);
        if(shadow){gl.depthMask(true);gl.disable(gl.BLEND);}
    }
    return {
        render(id,t,yaw) {
            const ratio=Math.min(2,window.devicePixelRatio||1);
            const w=Math.round(canvas.clientWidth*ratio),h=Math.round(canvas.clientHeight*ratio);
            if(!w||!h) return;
            if(canvas.width!==w||canvas.height!==h){canvas.width=w;canvas.height=h;}
            gl.viewport(0,0,w,h);
            gl.clear(gl.COLOR_BUFFER_BIT|gl.DEPTH_BUFFER_BIT);
            const pitch=id==='Pushups'?.24:.105;
            const c=Math.cos(yaw),s=Math.sin(yaw),v=Math.sin(pitch),u=Math.cos(pitch);
            gl.uniformMatrix3fv(uniforms.view,false,[c,-s*v,s*u,0,u,v,-s,-c*v,c*u]);
            const e=exercises[id], height=Math.max(e.height,(id==='Pullups'?1.56:id==='Pushups'?1.63+.4*Math.abs(s):2.08)*h/w);
            focus=e.center;
            gl.uniform2f(uniforms.size,height*w/h,height);
            athlete(id,t,draw);
        },
        dispose(){
            for(const m of Object.values(models)){gl.deleteBuffer(m.v);gl.deleteBuffer(m.i);}
            gl.deleteProgram(program);
        }
    };
}
