// Metres, +Y up, +Z forward. Pose sampling is independent of the UI and frame rate.
export const exercises = {
    Barbell_Squat: {period:4, yaw:.62, height:2.10, center:0.93, phases:['Zejście','Powrót']},
    Pushups: {period:4, yaw:1.33, height:1.48, center:0.32, phases:['Opuszczanie','Powrót']},
    Pullups: {period:4, yaw:2.86, height:2.68, center:1.41, phases:['Podciąganie','Opuszczanie']}
};
export const add=(a,b)=>a.map((v,i)=>v+b[i]);
export const sub=(a,b)=>a.map((v,i)=>v-b[i]);
export const mul=(a,s)=>a.map(v=>v*s);
export const unit=a=>mul(a,1/(Math.hypot(...a)||1));
export const cross=([x,y,z],[a,b,c])=>[y*c-z*b,z*a-x*c,x*b-y*a];
const mix=(a,b,t)=>add(a,mul(sub(b,a),t));
const X=[1,0,0], Y=[0,1,0], Z=[0,0,1];

// Solve the arm as two rigid bones with the elbow on the requested side of the reach axis.
function elbow(a,b,hint) {
    const axis=unit(sub(b,a)), length=Math.hypot(...sub(b,a));
    const along=(length*length+.308**2-.276**2)/(2*length);
    const bend=unit(cross(axis,cross(hint,axis)));
    return add(add(a,mul(axis,along)),mul(bend,Math.sqrt(Math.max(0,.308**2-along**2))));
}

export function pose(id,phase,female=false) {
    const squat=id==='Barbell_Squat', push=id==='Pushups';
    // Continuous eccentric and concentric phases. Ease into the reversals.
    const time=phase*exercises[id].period;
    const drive=squat ? Math.min(time/2.24,(4-time)/1.76) : Math.min(time,4-time)/2;
    // Ease more gently into the change of direction under load.
    const cycle=.5-.5*Math.cos(Math.PI*drive);
    const effort=drive*(1-drive);
    const u=cycle+(phase>.5&&push?.84:squat&&phase>.56?-.63:!squat&&!push&&phase<.5?.92:0)*effort*effort;
    const hipWidth=female?.107:.093;
    const span=female?.179:.203;
    const sway=Math.sin((phase%1)*Math.PI*2);
    let tilt, hip, ankle, knee, bar;
    if(squat) {
        const a=.055+.50*u+.056*Math.sin(Math.PI*u), b=.065+1.45*u;
        // Project bones onto the sagittal plane as the knees move outwards.
        const lateralKnee=.164+.064*u;
        const tibia=Math.sqrt(.432**2-(lateralKnee-.18)**2);
        const femur=Math.sqrt(.441**2-(lateralKnee-hipWidth)**2);
        ankle=[0,.092,-.045];
        knee=add(ankle,[0,tibia*Math.cos(a),tibia*Math.sin(a)]);
        hip=add(knee,[0,femur*Math.cos(b),-femur*Math.sin(b)]);
        tilt=Math.asin((.02-hip[2])/.55)+.13+.012*sway*u;
    } else if(push) {
        // Pivot on the balls of the feet, keep the hip on the line through shoulder and ankle.
        const h=.63-.404*u;
        ankle=[0,.132,-.836];
        tilt=Math.acos((h-ankle[1])/1.427);
        const line=[0,Math.cos(tilt),Math.sin(tilt)];
        knee=add(ankle,mul(line,.432));
        hip=add(knee,mul(line,.441));
    } else {
        const bend=.20+.105*u-.066*sway;
        tilt=-.04-.18*u-.063*Math.sin(Math.PI*u);
        hip=[0,1.24+.547*u,-.015-.028*u];
        knee=add(hip,[0,-.441*Math.cos(bend),.441*Math.sin(bend)]);
        const shin=bend+.28-.065*sway;
        ankle=add(knee,[0,-.432*Math.cos(shin),-.432*Math.sin(shin)]);
        bar=[0,2.38,0];
    }
    const up=[0,Math.cos(tilt),Math.sin(tilt)],front=[0,-Math.sin(tilt),Math.cos(tilt)];
    const body=(x,y,z)=>add(add(hip,[x,0,0]),add(mul(up,y),mul(front,z)));
    if(squat) bar=body(0,.544,-.084);
    const sides=[-1,1].map(s=>{
        const pull=!push&&!squat;
        const shrug=pull?.034*(1-u)**4:0;
        const shoulder=body((span-shrug*.47-(push?.01*u:0))*s,.554+shrug,push?.012-.035*u:pull?-.019*u:0);
        const wrist=push ? [s*(female?.27:.294),.071,.556] : add(bar,[s*(squat?(female?.333:.365):(female?.323:.352)),-.031,squat?-.021:0]);
        const joint=elbow(shoulder,wrist,push?[s*(.55+.24*u),0,-1]:squat?[s*.34,-1,-.42]:[s*.66,-1,-.69]);
        return {s,shoulder,wrist,elbow:joint,hip:body(hipWidth*s,0,0),
            knee:add(knee,[s*(squat?.164+.064*u:.084),0,0]),
            ankle:add(ankle,[s*(squat?.18:.09),0,0])};
    });
    const breath=.5-.5*Math.cos(Math.PI*2*(phase-(squat?.04:push?-.025:.48)));
    const eyelid=(phase-(squat?.89:push?.78:.85))/.024;
    const blink=Math.exp(-eyelid*eyelid*2.7);
    return {breath,blink,female,phase,squat,push,bar,body,up,front,tilt,hip,sides,u};
}

// Each shape has a local vertical axis and a forward direction.
export function athlete(id,phase,draw,p=pose(id,phase)) {
    const {squat,push,bar,front,sides}=p;
    const pull=!push&&!squat;
    const dark='#26263e', shoe=p.female?'#9186c7':'#504c77', light='#fcfcff';
    const active=squat?'#22daca':push?'#ff526e':'#ac78ff';

    const part=(type,center,axis,width,length,depth,color,face=front)=>draw(type,center,axis,[width,length,depth],color,face);

    const bone=(type,a,b,w,d,color,face=front)=>part(type,mix(a,b,.5),sub(b,a),w,Math.hypot(...sub(b,a)),d,color,face);
    const rod=(a,b,r,c)=>bone('tube',a,b,r,r,c,Z);
    // Soft contact shadows in world space, beneath hand and foot placements.
    if(pull) part('shadow',[0,.18,0],Y,.36,1,.26,dark,Z);
    if(squat)part('shadow',[0,.001,-.07],Y,.57,1,.46,dark,Z);
    for(const {ankle,wrist} of sides){
        if(!pull) part('shadow',[ankle[0],0,ankle[2]+.025],Y,.154,1,.257,dark,Z);
        if(!pull) part('shadow',[ankle[0],.001,ankle[2]+(push?.045:.036)],Y,.094,1,push?.091:.198,dark,Z);
        if(push) part('shadow',[wrist[0],0,wrist[2]+.06],Y,.15,1,.22,dark,Z);
    }

    if(push) part('shadow',[0,.001,0],Y,.39-.09*p.u,1,1,dark,Z);
    if(bar){
        const half=squat?.89:.68;
        rod(add(bar,[-half,0,0]),add(bar,[half,0,0]),.017,'#9babc7');
        for(const s of [-1,1]){
            const sleeve=(v,len,r,c)=>part('tube',add(bar,[s*v,0,0]),X,r,len,r,c,Z);
            if(squat) {
                sleeve(.685,.20,.027,'#b6bedc');
                sleeve(.633,.058,.176,'#30304e');
                sleeve(.669,.021,.159,'#6b56c6');
                sleeve(.692,.03,.146,'#414461');
                sleeve(.711,.012,.07,'#b4b8dd');
                sleeve(.73,.026,.036,active);
                sleeve(.888,.006,.02,'#dedaff');
            }else{
                sleeve(.355,.227,.021,dark);
                sleeve(.466,.018,.023,active);
                sleeve(.658,.045,.045,'#676682');
                rod([s*.658,2.38,0],[s*.658,2.84,0],.023,'#646b8b');
            }
        }
    }
    // Articulated glove silhouette around the shaft. Keep the grip anchored
    // to the bar even as the forearm rotates through the repetition.
    if(bar) for(const {s,wrist,elbow} of sides){
        const grip=[wrist[0],bar[1],bar[2]];
        const offset=(x,y,z)=>add(grip,[x*s,y,z]);
        bone('tube',mix(elbow,wrist,.85),wrist,.039,.037,'#362f59',X);
        bone('tube',mix(elbow,wrist,.85),mix(elbow,wrist,.88),.04,.038,'#68e1c4',X);
        part('bun',offset(0,-.013,-.018),X,.035,.109,.033,'#352e56',Z);
        for(let i=0;i<4;i++){
            const x=(i-1.5)*.021;
            const size=.0115-i*.0005;
            bone('tube',offset(x,.005,-.032),offset(x,.031,-.009),size,size,'#504576',X);
            bone('tube',offset(x,.031,-.009),offset(x,.026,.022),size,size,'#61578a',X);
            bone('tube',offset(x,.026,.022),offset(x,-.004,.032),size,size,'#39345a',X);
        }
        bone('tube',offset(-.044,-.022,.0),offset(-.015,-.012,.03),.014,.014,'#504576',X);
    }
    for(const {s,ankle,knee} of sides){
        const shin=sub(knee,ankle);
        bone('tube',ankle,add(ankle,mul(shin,.135)),.043,.044,dark,Z);
        const shoeUp=push?[0,.15,-.989]:pull?[0,.82,.57]:Y;
        const toe=push?[0,-.989,-.15]:pull?[0,-.57,.82]:[s*.23,0,.973];
        const foot=(h,d)=>add(ankle,add(mul(shoeUp,h),mul(toe,d)));
        const length=push?.216:p.female?.253:.28;
        const center=push?.018:p.female?.043:.052;
        const lateral=unit(cross(toe,shoeUp));
        const at=(x,y,t)=>add(foot(y,center+t*length),mul(lateral,x));
        part('trainer',at(0,-.017,0),toe,.057,length,.059,shoe,shoeUp);
        part('sole',at(0,-.077,0),toe,.060,length,.015,light,shoeUp);
        part('sole',at(0,-.063,0),toe,.059,length,.007,'#7858cf',shoeUp);
        for(let i=0;i<4;i++){
            const t=-.085+.059*i, top=.045-.007*i;
            for(const sign of [-1,1]){
                bone('tube',at(sign*.031,top-.009,t),at(0,top+.001,t+.068),.0032,.0032,light,shoeUp);
            }
        }
        for(const sign of [-1,1]){
            bone('tube',at(sign*.049,-.045,.16),at(sign*.046,.016,-.16),.004,.005,'#a494ee',shoeUp);
        }
        part('tube',foot(-.060,center),shoeUp,.06,.008,length*.51,'#8e71ff',toe);
        for(let i=0;i<3;i++)part('tube',foot(.01-i*.008,.036+i*.019),shoeUp,.037,.008,.005,light,toe);
    }
}
