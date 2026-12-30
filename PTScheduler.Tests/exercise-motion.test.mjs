import test from 'node:test';
import assert from 'node:assert/strict';
import {pose,exercises,sub,athlete} from '../PTScheduler.Portal/wwwroot/motion/athlete.js';

import {bones} from '../PTScheduler.Portal/wwwroot/motion/skin.js';

const distance=(a,b)=>Math.hypot(...sub(a,b));
for(const female of [false,true])for(const id in exercises){
    test((female?'female ':'male ')+id + ' repeats, maintains contacts and keeps bone lengths stable',()=>{
        const start=pose(id,0,female);
        assert.deepEqual(start.sides,pose(id,1,female).sides);
        for(let i=0;i<=120;i++){
            const t=i/120;
            const p=pose(id,t,female);
            assert.ok(p.breath>=0 && p.breath<=1 && p.blink>=0 && p.blink<=1);
            const skin=bones(p);
            assert.equal(skin.length,14*16);
            assert.ok(skin.every(Number.isFinite));
            for(const [index,side] of p.sides.entries()){
                const first=start.sides[index];
                assert.ok(Math.abs(distance(side.shoulder,side.elbow)-.308)<.00001);
                assert.ok(Math.abs(distance(side.wrist,side.elbow)-.276)<.00001);
                assert.ok(Math.abs(distance(side.knee,side.ankle)-.432)<.005);
                assert.ok(Math.abs(distance(side.hip,side.knee)-.441)<.005);
                if(!p.squat) assert.deepEqual(side.wrist,first.wrist);
                if(p.squat) assert.ok(Math.abs(distance(side.wrist,p.bar)-distance(first.wrist,start.bar))<.00001);
                if(p.squat||p.push) assert.deepEqual(side.ankle,first.ankle);
            }
            athlete(id,t,(_,center,axis,scale)=>{
                assert.ok([...center,...axis,...scale].every(Number.isFinite));
                assert.ok(Math.hypot(...axis)>0 && scale.every(n=>n>0));
            },p);
        }
    });
}

test('squat changes direction smoothly with no frozen intervals',()=>{
    const depth=t=>pose('Barbell_Squat',t).u;
    assert.equal(depth(.56),1);
    for(let i=1;i<=100;i++){
        const change=depth(i/100)-depth((i-1)/100);
        assert.ok(i<=56?change>0:change<0);
    }
});

test('shoe soles meet the floor in squats and push-ups',()=>{
    for(const female of [false,true]) for(const id of ['Barbell_Squat','Pushups']){
        for(const t of [0,.25,.5,.75,1]){
            const p=pose(id,t,female);
            let soles=0;
            athlete(id,t,(type,c,axis,scale,color,up)=>{
                if(type!=='sole'||color!=='#fcfcff')return;
                soles++;
                const contact=p.push?c[1]+axis[1]*scale[1]*.5+up[1]*scale[2]*1.25:c[1]-scale[2];
                assert.ok(Math.abs(contact)<.003,'sole height '+contact);
            },p);
            assert.equal(soles,2);
        }
    }
});
