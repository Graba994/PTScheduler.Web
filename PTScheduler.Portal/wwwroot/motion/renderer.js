import {
    WebGLRenderer,Scene,PerspectiveCamera,Group,Mesh,InstancedMesh,Points,BufferGeometry,BufferAttribute,
    SphereGeometry,PlaneGeometry,RingGeometry,CircleGeometry,MeshPhysicalMaterial,MeshStandardMaterial,MeshBasicMaterial,ShaderMaterial,
    DirectionalLight,HemisphereLight,PMREMGenerator,Color,Matrix4,Vector2,Vector3,PCFShadowMap,NeutralToneMapping,
    AdditiveBlending,BackSide,DynamicDrawUsage,
    EffectComposer,RenderPass,UnrealBloomPass,OutputPass,ShaderPass,RoomEnvironment
} from './three.min.js';
import {athlete,pose,exercises,unit,cross} from './athlete.js';
import {headFrame} from './skin.js';
import {createBody,jerseyTexture} from './body.js';

// Lathed equipment. Each ring specifies height, width and depth at that height.
const shapes={
    bun:[[-.5,0],[-.4,.65],[-.2,.95],[.1,1],[.35,.76],[.5,0]],
    tube:[[-.5,0],[-.5,.9],[-.46,1],[.46,1],[.5,.9],[.5,0]],
    // Shoe sections run heel to toe, with a higher heel counter and curved toe box.
    trainer:[[-.5,0,0,.12],[-.47,.65,.79,.07],[-.39,.86,1.08,.15],[-.21,.89,1.04,.18],[-.05,.82,.86,.04],[.14,.96,.63,-.17],[.31,1,.48,-.29],[.43,.82,.41,-.26],[.49,.44,.28,-.19],[.5,0,0,-.18]],
    sole:[[-.5,0,0,.3],[-.48,.63,.88,.18],[-.4,.91,1,0],[-.28,.97,1,0],[-.07,.87,.82,.15],[.1,.94,.9,.09],[.26,1,1,0],[.37,.95,.96,.13],[.45,.78,.85,.57],[.49,.43,.7,1.1],[.5,0,0,1.25]]
};
function surface(rings) {
    const data=[], normals=[], indices=[], n=32;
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
            data.push(...point(i,j));
            normals.push(...normal);
            if(i){
                const k=i*n+j, l=i*n+(j+1)%n;
                indices.push(k-n,k,l,l,l-n,k-n);
            }
        }
    });
    const geometry=new BufferGeometry();
    geometry.setAttribute('position',new BufferAttribute(new Float32Array(data),3));
    geometry.setAttribute('normal',new BufferAttribute(new Float32Array(normals),3));
    geometry.setIndex(indices);
    return geometry;
}

// Equipment finishes, chosen from the palette in athlete.js.
const metal=new Set(['#9babc7','#b6bedc','#b4b8dd','#dedaff','#646b8b','#676682']);
const glow=new Set(['#22daca','#ff526e','#ac78ff','#68e1c4','#68efd0']);
const gloss=new Set(['#d8cfca','#2a1913','#6e4a32','#0c0809','#fffefa']);
const finish=color=>metal.has(color)?'metal':glow.has(color)?'glow':gloss.has(color)?'gloss':'matte';

function finishes(){
    const glowing=new MeshPhysicalMaterial({roughness:.35,metalness:.1,emissive:0xffffff,clearcoat:.6});
    glowing.onBeforeCompile=shader=>{
        shader.fragmentShader=shader.fragmentShader.replace('#include <emissivemap_fragment>',
            'totalEmissiveRadiance=vColor.rgb*1.6;');
    };
    glowing.customProgramCacheKey=()=>'hantly-glow';
    return {
        matte:new MeshPhysicalMaterial({roughness:.58,metalness:0,clearcoat:.25,clearcoatRoughness:.4,sheen:.5,sheenRoughness:.6,sheenColor:new Color('#8b74ff')}),
        metal:new MeshPhysicalMaterial({roughness:.18,metalness:1,clearcoat:.4,clearcoatRoughness:.15}),
        glow:glowing,
        gloss:new MeshPhysicalMaterial({roughness:.3,metalness:0,clearcoat:.7,clearcoatRoughness:.12,envMapIntensity:.6})
    };
}

// Gradient studio backdrop with a glow that always sits behind the athlete.
function backdrop(){
    const material=new ShaderMaterial({
        side:BackSide, depthWrite:false,
        uniforms:{glowDir:{value:new Vector3(0,0,-1)},time:{value:0}},
        vertexShader:`varying vec3 vDir;
            void main(){ vDir=normalize(position); gl_Position=projectionMatrix*modelViewMatrix*vec4(position,1.); }`,
        fragmentShader:`varying vec3 vDir; uniform vec3 glowDir; uniform float time;
            void main(){
                vec3 d=normalize(vDir);
                vec3 top=vec3(.004,.003,.014), mid=vec3(.018,.012,.05), floorTone=vec3(.002,.002,.008);
                vec3 c=mix(mid,top,smoothstep(.0,.6,d.y));
                c=mix(c,floorTone,smoothstep(.02,-.3,d.y));
                float g=max(0.,dot(d,normalize(glowDir)));
                c+=vec3(.03,.012,.085)*pow(g,4.)+vec3(.0,.03,.028)*pow(g,24.);
                float beam=smoothstep(.8,1.,g)*(.5+.5*sin(d.x*14.+time*.25));
                c+=vec3(.03,.015,.08)*beam*.3;
                gl_FragColor=vec4(c,1.);
            }`
    });
    const mesh=new Mesh(new SphereGeometry(30,48,24),material);
    mesh.renderOrder=-1;
    return mesh;
}

// Polished studio floor: reflections from the environment, soft shadows, a faint grid
// and a luminous ring around the athlete's base.
function stage(){
    const group=new Group();
    const floorMaterial=new MeshStandardMaterial({color:'#100d22',roughness:.72,metalness:.15,envMapIntensity:.08,transparent:true,depthWrite:true});
    floorMaterial.onBeforeCompile=shader=>{
        shader.vertexShader=shader.vertexShader
            .replace('#include <common>','#include <common>\nvarying vec2 vFloor;')
            .replace('#include <begin_vertex>','#include <begin_vertex>\nvFloor=(modelMatrix*vec4(position,1.)).xz;');
        shader.fragmentShader=shader.fragmentShader
            .replace('#include <common>','#include <common>\nvarying vec2 vFloor;')
            .replace('#include <color_fragment>',`#include <color_fragment>
                float r=length(vFloor);
                diffuseColor.a*=1.-smoothstep(2.4,6.5,r);`)
            .replace('#include <emissivemap_fragment>',`#include <emissivemap_fragment>
                vec2 cell=abs(fract(vFloor*2.-.5)-.5)/fwidth(vFloor*2.);
                float grid=1.-min(min(cell.x,cell.y),1.);
                totalEmissiveRadiance+=vec3(.16,.12,.42)*grid*.35*(1.-smoothstep(.8,4.5,length(vFloor)));`);
    };
    floorMaterial.customProgramCacheKey=()=>'hantly-floor';
    const floor=new Mesh(new PlaneGeometry(14,14),floorMaterial);
    floor.rotation.x=-Math.PI/2;
    floor.receiveShadow=true;
    group.add(floor);
    const halo=new Mesh(new CircleGeometry(1.25,64),new ShaderMaterial({
        transparent:true,depthWrite:false,blending:AdditiveBlending,
        vertexShader:`varying vec2 vUv; void main(){ vUv=position.xy; gl_Position=projectionMatrix*modelViewMatrix*vec4(position,1.); }`,
        fragmentShader:`varying vec2 vUv; void main(){ float r=length(vUv)/1.25; float a=pow(1.-r,2.)*.22; gl_FragColor=vec4(vec3(.32,.2,.95)*a,1.); }`
    }));
    halo.rotation.x=-Math.PI/2;
    halo.position.y=.002;
    group.add(halo);
    const ring=new Mesh(new RingGeometry(1.12,1.135,128),new MeshBasicMaterial({color:new Color('#3ff0d0').multiplyScalar(2.4),transparent:true,opacity:.85,depthWrite:false}));
    ring.rotation.x=-Math.PI/2;
    ring.position.y=.003;
    group.add(ring);
    const outer=new Mesh(new RingGeometry(1.32,1.338,128,1,0,Math.PI*1.35),new MeshBasicMaterial({color:new Color('#8f6bff').multiplyScalar(2),transparent:true,opacity:.7,depthWrite:false}));
    outer.rotation.x=-Math.PI/2;
    outer.position.y=.003;
    group.add(outer);
    return {group,floor,outer};
}

// Slow drifting motes catch the rim lights and add depth to the studio.
function motes(){
    const count=220, data=new Float32Array(count*4);
    for(let i=0;i<count;i++){
        const a=Math.random()*Math.PI*2, r=.9+Math.random()*2.6;
        data.set([Math.cos(a)*r,Math.random()*3.2,Math.sin(a)*r,Math.random()],i*4);
    }
    const geometry=new BufferGeometry();
    geometry.setAttribute('position',new BufferAttribute(data.filter((_,i)=>i%4!==3),3));
    geometry.setAttribute('seed',new BufferAttribute(data.filter((_,i)=>i%4===3),1));
    const material=new ShaderMaterial({
        transparent:true,depthWrite:false,blending:AdditiveBlending,
        uniforms:{time:{value:0},scale:{value:300}},
        vertexShader:`attribute float seed; uniform float time,scale; varying float vSeed; varying float vFade;
            void main(){
                vec3 p=position;
                p.y=mod(p.y+time*(.04+.05*seed),3.2);
                p.x+=.08*sin(time*.3+seed*20.);
                vSeed=seed;
                vFade=smoothstep(0.,.4,p.y)*(1.-smoothstep(2.6,3.2,p.y));
                vec4 mv=modelViewMatrix*vec4(p,1.);
                gl_PointSize=scale*(.008+.014*seed)/-mv.z;
                gl_Position=projectionMatrix*mv;
            }`,
        fragmentShader:`varying float vSeed; varying float vFade;
            void main(){
                float d=length(gl_PointCoord-.5);
                float a=smoothstep(.5,0.,d)*vFade*.6;
                vec3 c=mix(vec3(.55,.42,1.),vec3(.35,1.,.86),step(.62,vSeed));
                gl_FragColor=vec4(c*a,1.);
            }`
    });
    const points=new Points(geometry,material);
    points.frustumCulled=false;
    return {points,material};
}

const Vignette={
    uniforms:{tDiffuse:{value:null}},
    vertexShader:`varying vec2 vUv; void main(){ vUv=uv; gl_Position=projectionMatrix*modelViewMatrix*vec4(position,1.); }`,
    fragmentShader:`uniform sampler2D tDiffuse; varying vec2 vUv;
        void main(){
            vec4 c=texture2D(tDiffuse,vUv);
            float v=smoothstep(.38,1.,length((vUv-.5)*vec2(1.1,1.)));
            c.rgb*=1.-.5*v;
            gl_FragColor=c;
        }`
};

export function createRenderer(canvas,geometry,print) {
    const options={antialias:false,alpha:false,stencil:false,depth:true,powerPreference:'high-performance'};
    const context=canvas.getContext('webgl2',options);
    if(!context) return null;
    const renderer=new WebGLRenderer({canvas,context,...options});
    renderer.shadowMap.enabled=true;
    renderer.shadowMap.type=PCFShadowMap;
    renderer.toneMapping=NeutralToneMapping;
    renderer.toneMappingExposure=1.08;
    const scene=new Scene();
    const pmrem=new PMREMGenerator(renderer);
    const environment=pmrem.fromScene(new RoomEnvironment(),.04);
    scene.environment=environment.texture;
    scene.environmentIntensity=.42;
    const camera=new PerspectiveCamera(24,1,.05,80);

    const sky=backdrop();
    scene.add(sky);
    const floor=stage();
    scene.add(floor.group);
    const dust=motes();
    scene.add(dust.points);

    const hemi=new HemisphereLight('#c7c0ff','#1a1433',.55);
    scene.add(hemi);
    const key=new DirectionalLight('#fff6ee',2.7);
    key.castShadow=true;
    key.shadow.mapSize.set(2048,2048);
    key.shadow.camera.left=-2.4;key.shadow.camera.right=2.4;key.shadow.camera.top=2.4;key.shadow.camera.bottom=-2.4;
    key.shadow.camera.near=.5;key.shadow.camera.far=14;
    key.shadow.bias=-.0004;key.shadow.normalBias=.025;key.shadow.radius=5;
    const rimViolet=new DirectionalLight('#8b62ff',3.4);
    const rimMint=new DirectionalLight('#36f2d0',2.4);
    const fill=new DirectionalLight('#b9b4ff',.55);
    for(const light of [key,rimViolet,rimMint,fill]){scene.add(light);scene.add(light.target);}

    let jersey=jerseyTexture(print);
    const male=createBody(geometry,jersey);
    let female=null, femaleData=null;
    scene.add(male.mesh);

    const materials=finishes();
    const geometries=Object.fromEntries(Object.entries(shapes).map(([k,v])=>[k,surface(v)]));
    const parts={};
    for(const type of Object.keys(shapes)) for(const [name,material] of Object.entries(materials)){
        const mesh=new InstancedMesh(geometries[type],material,220);
        mesh.instanceMatrix.setUsage(DynamicDrawUsage);
        mesh.setColorAt(0,new Color());
        mesh.instanceColor.setUsage(DynamicDrawUsage);
        mesh.castShadow=true;mesh.receiveShadow=true;mesh.frustumCulled=false;
        mesh.count=0;
        parts[type+':'+name]=mesh;
        scene.add(mesh);
    }

    const composer=new EffectComposer(renderer);
    composer.renderTarget1.samples=4;
    composer.renderTarget2.samples=4;
    composer.addPass(new RenderPass(scene,camera));
    const bloom=new UnrealBloomPass(new Vector2(256,256),.4,.28,.86);
    composer.addPass(bloom);
    composer.addPass(new ShaderPass(Vignette));
    composer.addPass(new OutputPass());

    const matrix=new Matrix4(), colours=new Map();
    const colour=hex=>{let c=colours.get(hex);if(!c){c=new Color(hex);colours.set(hex,c);}return c;};
    function draw(type,center,axis,scale,color,face){
        if(type==='shadow') return;
        const mesh=parts[type+':'+finish(color)];
        if(!mesh||mesh.count>=220) return;
        const y=unit(axis);
        let x=cross(y,face);
        if(Math.hypot(...x)<.0001) x=cross(y,Math.abs(y[0])<.9?[1,0,0]:[0,1,0]);
        x=unit(x);
        const z=cross(x,y);
        matrix.set(
            x[0]*scale[0],y[0]*scale[1],z[0]*scale[2],center[0],
            x[1]*scale[0],y[1]*scale[1],z[1]*scale[2],center[1],
            x[2]*scale[0],y[2]*scale[1],z[2]*scale[2],center[2],
            0,0,0,1);
        mesh.setMatrixAt(mesh.count,matrix);
        mesh.setColorAt(mesh.count,colour(color));
        mesh.count++;
    }

    const reduced=matchMedia('(prefers-reduced-motion: reduce)').matches;
    const born=performance.now();
    const v=new Vector3(), focusV=new Vector3();
    let lastW=0,lastH=0;
    return {
        setPrint(image){
            const next=jerseyTexture(image);
            male.setJersey(next);female?.setJersey(next);
            jersey.dispose();jersey=next;
        },
        render(id,t,yaw,femaleGeometry,zoom=0,highlights=3) {
            const ratio=Math.min(2,Math.max(1.25,window.devicePixelRatio||1));
            const w=canvas.clientWidth,h=canvas.clientHeight;
            if(!w||!h) return;
            if(w!==lastW||h!==lastH||renderer.getPixelRatio()!==ratio){
                renderer.setPixelRatio(ratio);
                renderer.setSize(w,h,false);
                composer.setPixelRatio(ratio);
                composer.setSize(w,h);
                lastW=w;lastH=h;
            }
            const now=performance.now(), time=(now-born)/1000;
            const p=pose(id,t,!!femaleGeometry);
            // Follow the moving muscle group, including the underside of the chest.
            const target=p.squat?p.hip.map((v,i)=>(v+p.sides[0].knee[i]*(i===0?0:1))*.5):
                p.body(0,p.push?.452:.37,p.push?.083:-.064);
            const wide=p.push?.105:.075;
            const pitch=wide+zoom*((p.push?-p.tilt:p.squat?.12:0)-wide);
            const e=exercises[id], s=Math.sin(yaw);
            const full=Math.max(e.height,(id==='Pullups'?1.56:id==='Pushups'?1.63+.4*Math.abs(s):2.08)*h/w);
            const tight=Math.max(p.squat?.94:.87,(p.squat?.83:.96)*h/w);
            const height=full+(tight-full)*zoom;
            const focus=target.map((n,i)=>n*zoom+(i===1?e.center*(1-zoom):0));
            // A short dolly-in when the viewer opens.
            const intro=reduced?1:Math.min(1,time/1.6), ease=1-Math.pow(1-intro,3);
            const orbit=yaw-.55*(1-ease), lift=pitch+.12*(1-ease);
            const fov=camera.fov*Math.PI/180;
            const distance=(height*.46)/Math.tan(fov/2)*(1+.45*(1-ease));
            const dir=[Math.sin(orbit)*Math.cos(lift),Math.sin(lift),Math.cos(orbit)*Math.cos(lift)];
            focusV.set(...focus);
            camera.aspect=w/h;
            camera.position.set(focus[0]+dir[0]*distance,focus[1]+dir[1]*distance,focus[2]+dir[2]*distance);
            camera.up.set(0,1,0);
            camera.lookAt(focusV);
            camera.updateProjectionMatrix();
            // Studio lights travel with the camera so the silhouette always reads.
            const place=(light,angle,height,dist)=>{
                light.position.set(focus[0]+Math.sin(orbit+angle)*dist,height,focus[2]+Math.cos(orbit+angle)*dist);
                light.target.position.set(focus[0],focus[1],focus[2]);
            };
            place(key,-.6,4.6,3.6);
            place(fill,1.2,1.6,4);
            place(rimViolet,Math.PI-.75,3.2,3.4);
            place(rimMint,Math.PI+.85,2.4,3.4);
            sky.position.copy(focusV);
            v.set(-dir[0],-.15,-dir[2]).normalize();
            sky.material.uniforms.glowDir.value.copy(v);
            sky.material.uniforms.time.value=time;
            dust.material.uniforms.time.value=reduced?0:time;
            dust.material.uniforms.scale.value=h*renderer.getPixelRatio()*.9;
            const center=p.push?[0,0,-.14]:p.squat?[0,0,-.05]:[0,0,0];
            floor.group.position.set(center[0],0,center[2]);
            floor.outer.rotation.z=reduced?0:time*.12;
            floor.group.visible=camera.position.y>.04;

            for(const mesh of Object.values(parts)) mesh.count=0;
            if(!p.push||zoom<.045) athlete(id,t,draw,p);
            // The body mesh contains eyelids and open sockets. Seat the eyes
            // in the head's local frame so gaze follows all three rotations.
            const head=headFrame(p);
            const scale=femaleGeometry?.097:.095;
            for(const sign of [-1,1]){
                const at=(x,y,z)=>head.origin.map((v,i)=>v+scale*((i===0?sign*x:0)+head.up[i]*(y-7.089)+head.front[i]*(z-.191)));
                const y=femaleGeometry?8.115:8.191;
                const z=femaleGeometry?1.376:1.461;
                const eye=(x,dy,dz,w,h,d,color)=>draw('bun',at(x,y+dy-.016*p.blink,z+dz-.036*p.blink),head.up,[w*scale,h*scale*(1-.98*p.blink),d*scale],color,head.front);
                // Sclera, limbal ring, iris, pupil and a catchlight.
                eye(.309,-.004,-.132,.138,.226,.13,'#d8cfca');
                eye(.305,.006,.004,.066,.128,.014,'#2a1913');
                eye(.305,.007,.009,.057,.111,.013,'#6e4a32');
                eye(.305,.008,.019,.026,.051,.008,'#0c0809');
                eye(.305-.018*sign,.026,.027,.012,.022,.005,'#fffefa');
            }
            if(femaleGeometry){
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
            for(const mesh of Object.values(parts)){
                mesh.instanceMatrix.needsUpdate=true;
                if(mesh.instanceColor) mesh.instanceColor.needsUpdate=true;
            }

            if(femaleGeometry&&femaleGeometry!==femaleData){
                female?.dispose();
                if(female) scene.remove(female.mesh);
                female=createBody(femaleGeometry,jersey);
                femaleData=femaleGeometry;
                scene.add(female.mesh);
            }
            const body=femaleGeometry?female:male;
            male.mesh.visible=!femaleGeometry;
            if(female) female.mesh.visible=!!femaleGeometry;
            body.update(p,highlights,reduced?0:time);
            bloom.strength=.36+.16*(highlights?p.u:0);
            composer.render();
        },
        dispose(){
            for(const g of Object.values(geometries)) g.dispose();
            for(const m of Object.values(materials)) m.dispose();
            for(const mesh of Object.values(parts)) mesh.dispose();
            male.dispose();female?.dispose();jersey.dispose();
            sky.geometry.dispose();sky.material.dispose();
            floor.group.traverse(o=>{o.geometry?.dispose();o.material?.dispose();});
            dust.points.geometry.dispose();dust.material.dispose();
            environment.dispose();pmrem.dispose();
            composer.dispose();
            renderer.dispose();
            renderer.forceContextLoss();
        }
    };
}
