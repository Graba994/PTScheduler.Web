import {createRenderer} from './renderer.js';
import {exercises} from './athlete.js';

// One player per visible exercise viewer. dispose() is also used on enhanced navigation.
export function mountPlayer(host,initial,geometry) {
    const canvas=host.querySelector('canvas'), stage=host.querySelector('.mp-stage');
    const play=host.querySelector('[data-play]'), speed=host.querySelector('[data-speed]');
    const range=host.querySelector('input'), phase=host.querySelector('.mp-phase');
    const mode=host.querySelector('[data-mode]');
    const map=host.querySelector('.mp-map'), motion=host.querySelector('.mp-motion');
    const reduced=matchMedia('(prefers-reduced-motion: reduce)');
    const events=new AbortController();
    const on=(el,type,fn)=>el.addEventListener(type,fn,{signal:events.signal});
    let id=initial, yaw=exercises[id].yaw, t=0, rate=1, last=0, frame=0;
    let visible=false, playing=!reduced.matches, staticMode=false, pointer=null;
    let renderer, female;
    const models=host.querySelectorAll('[data-model]');
    let selected='male';
    for(const button of models) on(button,'click',async ()=>{
        const choice=button.dataset.model;
        if(!female && choice==='female'){
            button.disabled=true;
            button.textContent='Wczytywanie…';
            try {
                const response=await fetch('/motion/trainer-f.bin',{signal:events.signal});
                if(!response.ok) throw Error();
                female=await response.arrayBuffer();
            } catch {
                button.textContent='Ponów próbę';
                return;
            } finally { button.disabled=false; }
            button.textContent='Kobieta';
        }
        if(events.signal.aborted||!renderer)return;
        selected=choice;
        models.forEach(b=>b.setAttribute('aria-pressed',String(b===button)));
        sync();
    });
    function label(){
        play.innerHTML=playing?'<i class="bi bi-pause-fill"></i> Pauza':'<i class="bi bi-play-fill"></i> Odtwórz';
        play.setAttribute('aria-label',playing?'Wstrzymaj animację':'Odtwórz animację');
    }
    function render(){
        if(!renderer||staticMode) return;
        renderer.render(id,t,yaw,selected==='female'?female:null);
        range.value=Math.round(t*1000);
        const text=id==='Barbell_Squat' && ((t>=.4&&t<.6)||t>=.8) ? 'Zatrzymanie' : exercises[id].phases[t<.5?0:1];
        if(phase.textContent!==text) phase.textContent=text;
    }
    function tick(now){
        frame=0;
        if(!playing||!visible||staticMode||document.hidden||pointer!==null) return;
        if(!last||now-last>=31){
            if(last) t=(t+Math.min(now-last,100)*rate/(1000*exercises[id].period))%1;
            last=now;
            render();
        }
        frame=requestAnimationFrame(tick);
    }
    function sync(){
        cancelAnimationFrame(frame);
        last=0;
        if(visible&&!staticMode&&!document.hidden){
            render();
            if(playing) frame=requestAnimationFrame(tick);
        }
    }
    function setMap(value) {
        staticMode=value;
        map.hidden=!value;
        motion.hidden=value;
        mode.textContent=value?'Pokaż ruch 3D':'Pokaż mapę mięśni';
        sync();
    }
    function fallback(){
        setMap(true);
        mode.hidden=true;
    }
    const observer=new IntersectionObserver(entries=>{
        visible=entries[0].isIntersecting;
        if(visible&&!renderer){
            try { renderer=createRenderer(canvas,geometry); } catch { renderer=null; }
            if(!renderer){fallback();observer.disconnect();return;}
            mode.hidden=false;
            setMap(false);
        }
        sync();
    });
    observer.observe(host);
    const resize=new ResizeObserver(()=>{if(visible) render();});
    resize.observe(stage);
    on(document,'visibilitychange',sync);
    on(reduced,'change',()=>{playing=!reduced.matches;label();sync();});
    on(canvas,'webglcontextlost',event=>{event.preventDefault();fallback();});
    on(canvas,'webglcontextrestored',()=>{
        renderer=createRenderer(canvas,geometry);
        if(renderer){mode.hidden=false;setMap(false);}
    });
    on(play,'click',()=>{playing=!playing;label();sync();});
    on(speed,'click',()=>{
        rate=rate===1?.5:1;
        speed.textContent=rate===1?'1×':'0,5×';
        speed.setAttribute('aria-pressed',String(rate!==1));
    });
    on(range,'input',()=>{playing=false;t=Number(range.value)/1000;label();sync();});
    on(mode,'click',()=>setMap(!staticMode));
    on(canvas,'pointerdown',e=>{
        if(pointer!==null||e.button!==0) return;
        pointer=e.pointerId;
        canvas.setPointerCapture(pointer);
        startX=e.clientX;
        startYaw=yaw;
    });
    let startX=0,startYaw=0;
    on(canvas,'pointermove',e=>{
        if(pointer!==e.pointerId) return;
        yaw=startYaw+(e.clientX-startX)*Math.PI*2/canvas.clientWidth;
        render();
    });
    on(canvas,'lostpointercapture',e=>{if(pointer===e.pointerId){pointer=null;sync();}});
    on(canvas,'keydown',e=>{
        if(e.key==='ArrowRight'||e.key==='ArrowLeft'){
            e.preventDefault();
            yaw+=(e.key==='ArrowRight'?1:-1)*Math.PI/12;render();
        }
    });
    on(host.querySelector('[data-reset]'),'click',()=>{yaw=exercises[id].yaw;render();});
    label();
    return {
        select(next){
            if(!Object.hasOwn(exercises,next)) return;
            id=next;t=0;yaw=exercises[id].yaw;
            sync();
        },
        dispose(){
            cancelAnimationFrame(frame);
            events.abort();
            observer.disconnect();resize.disconnect();
            renderer?.dispose();
            motion.hidden=true;mode.hidden=true;map.hidden=false;
        }
    };
}
