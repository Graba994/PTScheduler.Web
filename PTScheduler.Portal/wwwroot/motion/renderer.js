import {athlete,pose,exercises,unit,cross} from './athlete.js';

import {createSkin,headFrame} from './skin.js';

// Lathed equipment. Each ring specifies height, width and depth at that height.
const shapes={
    bun:[[-.5,0],[-.4,.65],[-.2,.95],[.1,1],[.35,.76],[.5,0]],
    shadow:[[0,0],[0,1]],
    tube:[[-.5,0],[-.5,.9],[-.46,1],[.46,1],[.5,.9],[.5,0]],
    // Shoe sections run heel to toe, with a higher heel counter and curved toe box.
    trainer:[[-.5,0,0,.12],[-.47,.65,.79,.07],[-.39,.86,1.08,.15],[-.21,.89,1.04,.18],[-.05,.82,.86,.04],[.14,.96,.63,-.17],[.31,1,.48,-.29],[.43,.82,.41,-.26],[.49,.44,.28,-.19],[.5,0,0,-.18]],
    sole:[[-.5,0,0,.3],[-.48,.63,.88,.18],[-.4,.91,1,0],[-.28,.97,1,0],[-.07,.87,.82,.15],[.1,.94,.9,.09],[.26,1,1,0],[.37,.95,.96,.13],[.45,.78,.85,.57],[.49,.43,.7,1.1],[.5,0,0,1.25]]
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
    float edge=pow(max(0.,1.-abs(n.z)),3.);
    float shine=pow(max(0.,dot(n,normalize(l+vec3(0,0,1)))),28.);
    vec3 c=color*(.66+.39*diff+.12*n.y)+vec3(.09,.10,.14)*shine;
    c+=edge*vec3(.22,.19,.36)+vec3(.19,.16,.34)*max(0.,dot(n,normalize(vec3(.8,.5,-.4))));
    gl_FragColor=vec4(c,1.);
}`;

export function createRenderer(canvas,geometry,print) {
    const gl=canvas.getContext('webgl',{alpha:true,antialias:true,premultipliedAlpha:true});
    if(!gl) return null;
    const skin=createSkin(gl,geometry);
    let femaleSkin;
    const atlas=gl.createTexture();
    gl.activeTexture(gl.TEXTURE0);
    gl.bindTexture(gl.TEXTURE_2D,atlas);
    gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_WRAP_S,gl.CLAMP_TO_EDGE);
    gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_WRAP_T,gl.CLAMP_TO_EDGE);
    gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_MIN_FILTER,gl.LINEAR_MIPMAP_LINEAR);
    function setPrint(image){
        gl.bindTexture(gl.TEXTURE_2D,atlas);
        if(image){
            gl.pixelStorei(gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL,true);
            gl.texImage2D(gl.TEXTURE_2D,0,gl.RGBA,gl.RGBA,gl.UNSIGNED_BYTE,image);
        }else gl.texImage2D(gl.TEXTURE_2D,0,gl.RGBA,1,1,0,gl.RGBA,gl.UNSIGNED_BYTE,null);
        gl.generateMipmap(gl.TEXTURE_2D);
    }
    setPrint(print);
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
    let focus;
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
        gl.uniform3f(uniforms.center,center[0]-focus[0],center[1]-focus[1],center[2]-focus[2]);
        const rgb=parseInt(color.slice(1),16);
        gl.uniform3f(uniforms.color,(rgb>>16)/255,((rgb>>8)&255)/255,(rgb&255)/255);
        const shadow=type==='shadow';
        gl.uniform1i(uniforms.shadow,shadow?1:0);
        if(shadow){gl.depthMask(false);gl.enable(gl.BLEND);}
        gl.drawElements(gl.TRIANGLES,m.count,gl.UNSIGNED_SHORT,0);
        if(shadow){gl.depthMask(true);gl.disable(gl.BLEND);}
    }
    return {
        setPrint,
        render(id,t,yaw,female,zoom=0,highlights=true) {
            const ratio=Math.min(2.25,Math.max(1.55,window.devicePixelRatio||1));
            const w=Math.round(canvas.clientWidth*ratio),h=Math.round(canvas.clientHeight*ratio);
            if(!w||!h) return;
            if(canvas.width!==w||canvas.height!==h){canvas.width=w;canvas.height=h;}
            gl.useProgram(program);gl.enableVertexAttribArray(pos);gl.enableVertexAttribArray(normal);
            gl.viewport(0,0,w,h);
            gl.clear(gl.COLOR_BUFFER_BIT|gl.DEPTH_BUFFER_BIT);
            const p=pose(id,t,!!female);
            // Follow the moving muscle group, including the underside of the chest.
            const target=p.squat?p.hip.map((v,i)=>(v+p.sides[0].knee[i]*(i===0?0:1))*.5):
                p.body(0,p.push?.452:.37,p.push?.083:-.064);
            const wide=p.push?.105:.075;
            const pitch=wide+zoom*((p.push?-p.tilt:p.squat?.12:0)-wide);
            const c=Math.cos(yaw),s=Math.sin(yaw),v=Math.sin(pitch),u=Math.cos(pitch);
            const view=[c,-s*v,s*u,0,u,v,-s,-c*v,c*u];
            gl.uniformMatrix3fv(uniforms.view,false,view);
            const e=exercises[id], full=Math.max(e.height,(id==='Pullups'?1.56:id==='Pushups'?1.63+.4*Math.abs(s):2.08)*h/w);
            const tight=Math.max(p.squat?.94:.87,(p.squat?.83:.96)*h/w);
            const height=full+(tight-full)*zoom;
            focus=target.map((n,i)=>n*zoom+(i===1?e.center*(1-zoom):0));
            gl.uniform2f(uniforms.size,height*w/h,height);
            if(!p.push||zoom<.045) athlete(id,t,draw,p);
            // The body mesh contains eyelids and open sockets. Seat the eyes
            // in the head's local frame so gaze follows all three rotations.
            const head=headFrame(p);
            const scale=female?.097:.095;
            for(const sign of [-1,1]){
                const at=(x,y,z)=>head.origin.map((v,i)=>v+scale*((i===0?sign*x:0)+head.up[i]*(y-7.089)+head.front[i]*(z-.191)));
                const y=female?8.115:8.191;
                const z=female?1.376:1.461;
                const eye=(x,dy,dz,w,h,d,color)=>draw('bun',at(x,y+dy-.016*p.blink,z+dz-.036*p.blink),head.up,[w*scale,h*scale*(1-.98*p.blink),d*scale],color,head.front);
                eye(.309,0,-.122,.151,.244,.134,'#dac3ae');
                eye(.305,.007,.007,.061,.118,.015,'#38241f');
                eye(.305,.008,.018,.039,.079,.008,'#150e13');
                eye(.305-.016*sign,.024,.026,.011,.021,.005,'#fffefa');
            }
            if(female){
                femaleSkin??=createSkin(gl,female);
                const {up,front,origin}=head;
                const knot=origin.map((a,i)=>a+.177*up[i]-.062*front[i]);
                const hairAxis=unit(up.map((v,i)=>.54*v-.84*front[i]));
                draw('bun',knot,hairAxis,[.049,.101,.048],'#301c23',up);
                const tie=knot.map((v,i)=>v+.023*hairAxis[i]);
                draw('tube',tie,hairAxis,[.042,.016,.042],'#68efd0',up);
                // Sweep a tied ponytail back, then down. Lag the tip behind the trunk.
                let last=tie;
                for(let j=1;j<=9;j++){
                    const k=j/9;
                    const next=tie.map((v,i)=>v+(.176*k-.045*k*k)*hairAxis[i]
                        -(i===1?.172*k*k:0)+(i===2?.016*k*k*Math.sin(6.283*t-.8*k):0));
                    const radius=.035*(1-.69*k*k);
                    const axis=next.map((v,i)=>v-last[i]);
                    draw('bun',last.map((v,i)=>(v+next[i])*.5),axis,[radius,Math.hypot(...axis)+radius*1.43,radius*.86],'#321e25',[1,0,0]);
                    last=next;
                }
            }
            gl.disableVertexAttribArray(pos);gl.disableVertexAttribArray(normal);
            (female?femaleSkin:skin).draw(p,view,height*w/h,height,focus,highlights);
        },
        dispose(){
            for(const m of Object.values(models)){gl.deleteBuffer(m.v);gl.deleteBuffer(m.i);}
            gl.deleteTexture(atlas);
            femaleSkin?.dispose();skin.dispose();gl.deleteProgram(program);
        }
    };
}
