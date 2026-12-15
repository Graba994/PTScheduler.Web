// Metres, +Y up, +Z forward. Pose sampling is independent of the UI and frame rate.
export const exercises = {
    Barbell_Squat: {period:4.5, yaw:1.04, height:2.16, center:0.93, phases:['Zejście','Powrót']},
    Pushups: {period:3.6, yaw:1.03, height:1.48, center:0.32, phases:['Opuszczanie','Powrót']},
    Pullups: {period:4.2, yaw:2.55, height:2.68, center:1.41, phases:['Podciąganie','Opuszczanie']}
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

export function pose(id,phase) {
    const squat=id==='Barbell_Squat', push=id==='Pushups';
    const u=.5-.5*Math.cos(phase*Math.PI*2);
    let tilt, hip, ankle, knee, bar;
    if(squat) {
        const a=.06+.50*u, b=.09+1.49*u;
        // Project bones onto the sagittal plane as the knees move outwards.
        const lateralKnee=.164+.064*u;
        const tibia=Math.sqrt(.432**2-(lateralKnee-.18)**2);
        const femur=Math.sqrt(.441**2-(lateralKnee-.093)**2);
        ankle=[0,.092,-.045];
        knee=add(ankle,[0,tibia*Math.cos(a),tibia*Math.sin(a)]);
        hip=add(knee,[0,femur*Math.cos(b),-femur*Math.sin(b)]);
        tilt=Math.asin((.02-hip[2])/.55)+.13;
    } else if(push) {
        // Pivot on the balls of the feet, keep the hip on the line through shoulder and ankle.
        const h=.63-.436*u;
        ankle=[0,.132,-.836];
        tilt=Math.acos((h-ankle[1])/1.427);
        const line=[0,Math.cos(tilt),Math.sin(tilt)];
        knee=add(ankle,mul(line,.432));
        hip=add(knee,mul(line,.441));
    } else {
        tilt=-.04-.21*u;
        hip=[0,1.24+.547*u,-.015-.023*u];
        knee=add(hip,[0,-.43,.10]);
        ankle=add(knee,[0,-.376,-.213]);
        bar=[0,2.38,0];
    }
    const up=[0,Math.cos(tilt),Math.sin(tilt)],front=[0,-Math.sin(tilt),Math.cos(tilt)];
    const body=(x,y,z)=>add(add(hip,[x,0,0]),add(mul(up,y),mul(front,z)));
    if(squat) bar=body(0,.555,-.088);
    const sides=[-1,1].map(s=>{
        const shoulder=body(.203*s,.554,0);
        const wrist=push ? [s*.294,.071,.556] : add(bar,[s*(squat?.365:.352),-.031,squat?-.021:0]);
        const joint=elbow(shoulder,wrist,push?[s*.62,0,-1]:squat?[s*.1,-1,-.38]:[s*.66,-1,-.69]);
        return {s,shoulder,wrist,elbow:joint,hip:body(.093*s,0,0),
            knee:add(knee,[s*(squat?.164+.064*u:.084),0,0]),
            ankle:add(ankle,[s*(squat?.18:.09),0,0])};
    });
    return {squat,push,bar,body,up,front,tilt,hip,sides,u};
}

// Each shape has a local vertical axis and a forward direction.
export function athlete(id,phase,draw) {
    const {squat,push,bar,body,up,front,tilt,hip,sides,u}=pose(id,phase);
    const pull=!push&&!squat;
    const skin='#d7deee', dark='#26263e', shoe='#444864', light='#fcfcff';
    const active=squat?'#22daca':push?'#ff526e':'#ac78ff';
    const aux=squat?'#e495bd':push?'#ffa878':'#6aaaff';
    const part=(type,center,axis,width,length,depth,color,face=front)=>draw(type,center,axis,[width,length,depth],color,face);
    const oval=(center,w,h,d,c,axis=up,face=front)=>part('oval',center,axis,w,2*h,d,c,face);
    const bone=(type,a,b,w,d,color,face=front)=>part(type,mix(a,b,.5),sub(b,a),w,Math.hypot(...sub(b,a)),d,color,face);
    const rod=(a,b,r,c)=>bone('tube',a,b,r,r,c,Z);
    // Soft contact shadows in world space, beneath hand and foot placements.
    if(pull) part('shadow',[0,.18,0],Y,.36,1,.26,dark,Z);
    for(const {ankle,wrist} of sides){
        if(!pull) part('shadow',[ankle[0],0,ankle[2]+.025],Y,.154,1,.257,dark,Z);
        if(push) part('shadow',[wrist[0],0,wrist[2]+.06],Y,.15,1,.22,dark,Z);
    }
    if(push) part('shadow',[0,0,0],Y,.43,1,1,dark,Z);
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
    // Rib cage, pelvis, neck and head.
    part('torso',body(0,.308,0),up,.207,.635,.122,skin);
    oval(body(0,.022,-.007),.168,.147,.117,dark);
    part('tube',body(0,.115,0),up,.149,.044,.108,dark);
    part('tube',body(0,.133,0),up,.148,.009,.108,'#8975ff');
    bone('oval',body(0,.538,0),body(0,.725,.028),.063,.066,skin);
    const headAngle=tilt*(squat?.34:push?.93:.54);
    const headUp=[0,Math.cos(headAngle),Math.sin(headAngle)],headFront=[0,-Math.sin(headAngle),Math.cos(headAngle)];
    const skull=add(body(0,.645,.019),mul(headUp,.115));
    const head=(x,y,z)=>add(add(skull,[x,0,0]),add(mul(headUp,y),mul(headFront,z)));
    part('head',skull,headUp,.092,.245,.109,skin,headFront);
    oval(head(0,.063,-.015),.096,.064,.110,dark,headUp,headFront);
    oval(head(0,-.02,.099),.016,.031,.019,skin,headUp,headFront);
    for(const {s,shoulder,wrist,elbow,hip:leg,knee,ankle} of sides){
        oval(head(s*.088,-.011,-.01),.014,.028,.018,skin,headUp,headFront);
        bone('oval',body(s*.012,.604,-.012),body(s*.215,.529,-.012),.057,.078,skin);
        oval(body(s*.092,.474,.083),.098,.074,.047,push?active:skin);
        oval(body(s*.125,.378,-.063),.071,.161,.057,pull?active:skin,add(up,[s*.22,0,0]));
        oval(body(s*.081,.489,-.081),.093,.105,.054,pull?aux:skin);
        for(let i=0;i<3;i++) oval(body(s*.041,.346-.066*i,.092-i*.004),.044,.037,.019,skin);
        // Deltoids, biceps, triceps and tapered forearm.
        const upper=sub(elbow,shoulder);
        bone('upper',elbow,shoulder,.059,.059,skin);
        oval(shoulder,.078,.091,.081,push?aux:skin,upper);
        oval(mix(shoulder,elbow,.53),.064,.124,.068,pull?aux:push?'#ffad8b':skin,upper);
        oval(elbow,.049,.051,.049,skin);
        bone('forearm',wrist,elbow,.051,.051,skin);
        bone('tube',mix(wrist,elbow,.08),mix(wrist,elbow,.175),.039,.038,dark);
        if(push){
            oval(add(wrist,[0,-.028,.041]),.049,.037,.082,skin,Y,Z);
            for(let f=-1;f<=2;f++) oval(add(wrist,[f*.021-.011,-.055,.122]),.011,.013,.047,skin,Y,Z);
        }else{
            oval(add(wrist,[0,.026,0]),.055,.059,.048,skin,Y,Z);
            oval(add(wrist,[-s*.03,.005,.033]),.026,.03,.022,skin,Y,Z);
        }
        // Thigh, shorts, patella and calf.
        const thigh=sub(leg,knee), shin=sub(knee,ankle);
        const thighFront=unit(cross(X,thigh)), calfFront=unit(cross(X,shin));
        bone('thigh',knee,leg,.088,.096,skin,thighFront);
        oval(add(mix(knee,leg,.48),mul(thighFront,.048)),.084,.192,.065,squat?active:skin,thigh,thighFront);
        oval(add(mix(knee,leg,.54),mul(thighFront,-.061)),.071,.168,.042,squat?aux:skin,thigh,thighFront);
        oval(add(leg,mul(front,-.036)),.095,.10,.10,squat?'#73517d':dark);
        bone('shorts',mix(knee,leg,.64),add(leg,mul(unit(thigh),.058)),.104,.126,dark,thighFront);
        bone('tube',mix(knee,leg,.64),mix(knee,leg,.67),.097,.12,'#927aff',thighFront);
        oval(knee,.065,.067,.067,skin);
        bone('calf',ankle,knee,.064,.064,skin,calfFront);
        oval(add(mix(ankle,knee,.62),mul(calfFront,-.033)),.053,.125,.043,squat?'#84c7e4':skin,shin,calfFront);
        bone('tube',ankle,mix(ankle,knee,.24),.041,.042,light,calfFront);
        const shoeUp=push?[0,.15,-.989]:pull?[0,.82,.57]:Y;
        const toe=push?[0,-.989,-.15]:pull?[0,-.57,.82]:[s*.23,0,.973];
        const foot=(h,d)=>add(ankle,add(mul(shoeUp,h),mul(toe,d)));
        oval(foot(-.028,.04),.058,.061,push?.093:.143,shoe,shoeUp,toe);
        oval(foot(-.069,.04),.061,.022,push?.093:.147,light,shoeUp,toe);
        oval(foot(.005,.072),.049,.024,.048,'#9581fb',shoeUp,toe);
    }
}
