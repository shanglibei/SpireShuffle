// Original light layers, in local card units. The origin is the card centre.
const {createCanvas,Path2D,loadImage}=require('@napi-rs/canvas');
const fs = require('node:fs'), path = require('node:path');
const W=384,H=528, COLS=12, N=120, FPS=30, scales=[1/4,0,3/8,3/8,1/2,3/4];
const out=path.join(__dirname,'..','SpireShuffle','Frames');
const tau=2*Math.PI, cos=Math.cos,sin=Math.sin,clamp=(v,a=0,b=1)=>Math.min(b,Math.max(a,v)), fract=v=>v-Math.floor(v);
function seeded(seed){return ()=>((seed=(Math.imul(seed,1664525)+1013904223)>>>0)/4294967296)}
const rgb=hex=>[0,2,4].map(i=>parseInt(hex.replace('#','').slice(i,i+2),16));
const alpha=(hex,a)=>'rgba('+rgb(hex).join(',')+','+clamp(a)+')';
function grad(g,colors){colors.forEach((t,i)=>Array.isArray(t)?g.addColorStop(t[0],t[1]):g.addColorStop(i/(colors.length-1),t));return g}
function lin(c,x,y,x2,y2,colors){return grad(c.createLinearGradient(x,y,x2,y2),colors)}
function rad(c,x,y,r,colors){return grad(c.createRadialGradient(x,y,0,x,y,r),colors)}
function shape(c,d,fill,stroke,width=1){
 let p=typeof d==='string'?new Path2D(d):d;
 if(fill){c.fillStyle=fill;c.fill(p)}
 if(stroke && width>0){c.strokeStyle=stroke;c.lineWidth=width;c.stroke(p)}
 return p;
}
function poly(c,points,fill,stroke,width=1){
 let p=new Path2D(); points.forEach(([x,y],i)=>i?p.lineTo(x,y):p.moveTo(x,y));p.closePath();return shape(c,p,fill,stroke,width)
}
function line(c,points,col,width=1){
 let p=new Path2D();points.forEach(([x,y],i)=>i?p.lineTo(x,y):p.moveTo(x,y));return shape(c,p,null,col,width)
}
function oval(c,x,y,rx,ry,fill,stroke,width=1){let p=new Path2D();p.ellipse(x,y,rx,ry,0,0,tau);return shape(c,p,fill,stroke,width)}
function round(c,x,y,rx,ry,r,fill,stroke,width=1){
 const p=new Path2D();p.roundRect(x-rx,y-ry,rx*2,ry*2,r);return shape(c,p,fill,stroke,width)
}
function at(c,x,y,a,sx,sy,fn){ c.save();c.translate(x,y);if(a)c.rotate(a);c.scale(sx,sy); fn();c.restore() }
function light(c,x,y,size,col,level=1,h=1){
 c.save();c.translate(x,y);c.scale(1,h);
 const ink=rad(c,0,0,size,[alpha(col,level),[.19,alpha(col,.57*level)],[.55,alpha(col,.14*level)],alpha(col,0)]);
 c.fillStyle=ink;c.fillRect(-size,-size,size*2,size*2);c.restore();
}
function star(c,x,y,r,col,level=1,tilt=0,aspect=.65){
 at(c,x,y,tilt,r*aspect,r,()=>{
 c.globalAlpha*=clamp(level);light(c,0,0,2.1,col,.86);light(c,0,0,.75,'#fff9e8',.8);
 shape(c,'M0 -1 Q.048 -.074 1 0 Q.06 .07 0 1 Q-.06 .07 -1 0 Q-.048 -.074 0 -1Z','#fffee7');
 });
}
module.exports={createCanvas,loadImage,W,H,N,FPS,COLS,scales,out,fs,path,tau,cos,sin,clamp,fract,seeded,rgb,alpha,lin,rad,shape,poly,line,oval,round,at,light,star};
