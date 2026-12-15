import test from 'node:test';
import assert from 'node:assert/strict';
import {pose,exercises,sub,athlete} from '../PTScheduler.Portal/wwwroot/motion/athlete.js';

const distance=(a,b)=>Math.hypot(...sub(a,b));
for(const id in exercises){
    test(id + ' repeats, maintains contacts and keeps bone lengths stable',()=>{
        const start=pose(id,0);
        assert.deepEqual(start.sides,pose(id,1).sides);
        for(let i=0;i<=120;i++){
            const t=i/120;
            const p=pose(id,t);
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
            });
        }
    });
}
