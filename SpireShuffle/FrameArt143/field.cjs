// Spatially continuous light fields on a transparent surface, in card-local units.
// No geometry or frame is painted. The entire interior is masked out.
const {W,H,cos,sin,tau,rgb,clamp,fract,seeded,createCanvas}=require('./draw.cjs');
const xHalf=124,yHalf=185,R=24.8,Q=Math.PI*R/2;
const L=4*(xHalf+yHalf+Q), half=L/2;
const ease=(a,b,x)=>{let t=clamp((x-a)/(b-a));return t*t*(3-2*t)};
const lerp=(a,b,t)=>a+(b-a)*t;
const hash=seeded(8121),noise=Float32Array.from({length:65536},()=>hash()*2-1);
function n2(x,y,wx,wy){
 let ix=Math.floor(x),iy=Math.floor(y),fx=x-ix,fy=y-iy;
 fx=fx*fx*(3-2*fx);fy=fy*fy*(3-2*fy);
 let l=ix&(wx-1),r=(ix+1)&(wx-1),t=(iy&(wy-1))*256,b=((iy+1)&(wy-1))*256;
 return lerp(lerp(noise[t+l],noise[t+r],fx),lerp(noise[b+l],noise[b+r],fx),fy);
}
const fieldMap=new Map();
function lookup(w,h){
 let id=w+'x'+h;if(fieldMap.has(id))return fieldMap.get(id);
 let a=[];
 // s is arclength along the rounded contour, starting at the top centre.
 for(let j=0;j<h;j++)for(let i=0;i<w;i++){
  const x=(i+.5)*W/w-W/2,y=(j+.5)*H/h-H/2;
  const xx=Math.abs(x)-xHalf,yy=Math.abs(y)-yHalf;
  const d=Math.hypot(Math.max(0,xx),Math.max(0,yy))+Math.min(0,Math.max(xx,yy))-R;
  if(d<-9||d>42)continue;
  let s,nx=0,ny=0;
  if(xx<=0){s=Math.abs(x);ny=Math.sign(y);}
  else if(yy<=0){s=xHalf+Q+yHalf-Math.abs(y);nx=Math.sign(x);}
  else{let a=Math.atan2(xx,yy);s=xHalf+R*a;nx=Math.sign(x)*sin(a);ny=Math.sign(y)*cos(a)}
  if(y>0)s=half-s;if(x<0)s=L-s;
  const u=s/L;
  let m=(.89+.23*sin(3*tau*u+.9)+.32*sin(5*tau*u+.5)+.16*cos(8*tau*u));
  a.push({i:(j*w+i)*4,x,y,s,u,theta:u*tau,d,nx,ny,m:clamp(m,.33,1.45),outside:ease(41.5,31,d)*ease(-7,1,d)});
 }
 fieldMap.set(id,a);return a;
}
function sample(u){
 let s=fract(u)*L, flipX=s>half;if(flipX)s=L-s;
 let flipY=s>L/4;if(flipY)s=half-s;
 let x,y,nx,ny;
 if(s<xHalf){x=s;y=-yHalf-R;nx=0;ny=-1}
 else if(s<xHalf+Q){let a=(s-xHalf)/R;nx=sin(a);ny=-cos(a);x=xHalf+R*nx;y=-yHalf+R*ny}
 else {x=xHalf+R;y=-yHalf+s-xHalf-Q;nx=1;ny=0}
 return [flipX?-x:x,flipY?-y:y,flipX?-nx:nx,flipY?-ny:ny];
}
function put(b,i,r,g,blue,a){
 const value=Math.round(255*clamp(a));if(value<2)return;
 b[i]=r;b[i+1]=g;b[i+2]=blue;b[i+3]=value
}
function fill(w,h,fn){
 const a=createCanvas(w,h),c=a.getContext('2d');
 const img=c.createImageData(w,h);
 for(const p of lookup(w,h))fn(img.data,p);
 c.putImageData(img,0,0);return a;
}
function glow(rank){
 const colors=['#76808d','#ffffff','#278cff','#8739fb','#ff930c','#f6340b'];
 const core=['#636c73','#ffffff','#9bdeff','#e5a5ff','#ffe690','#ff9551'];
 let a=rgb(colors[rank]),b=rgb(core[rank]);
 return fill(W,H,(buf,{i,x,y,d,theta,u,nx,ny,m,outside})=>{
  if(rank===1)return;
  if(rank===0){
   let grain=n2(32*u,d/5,32,8)*.23+n2(128*u,d/12,128,8)*.08;
   let v=clamp(.67+.16*Math.sin(4*theta+2.6)+grain);
   let l=17+18*v+35*ease(1,5,d);
   put(buf,i,l*.9,l,l*1.12,(.5+.37*v)*Math.exp(-Math.abs(d-.5)/(d<0?4:9.5))*ease(-9,-4,d)*ease(31,13,d));
   return;
  }
  // The quiet layer is distributed over the whole silhouette. No fixed
  // diagonal hot spots under either the static or the animated setting.
  const focus=clamp(.76+.10*sin(3*theta+.6)+.08*cos(7*theta-1.1),.50,1);
  const peak=(rank===2?.33:rank===3?.35:rank===4?.41:.48)*focus;
  const edge=Math.exp(-Math.abs(d-1.35)/3.85);
  const spread=rank===2?13.8:rank===5?16:14.8;
  const bloom=Math.exp(-((Math.max(0,d)/spread)**1.45));
  const v=clamp((edge*.54+.56*bloom)*peak*1.14);
  const l=clamp(edge*(.32+focus*.47));
  put(buf,i,lerp(a[0],b[0],l),lerp(a[1],b[1],l),lerp(a[2],b[2],l),v*outside);
 });
}
// Clockwise arclength, not a rotation about the centre. Each travelling
// pulse has a small forward flare, a broad tapered wake and a soft halo.
// The asymmetric wrap has zero value and slope across its back seam.
function plume(u,head,width,lead){
 const lag=fract(head-u+.5)-.5;
 return Math.exp(-Math.abs(lag)/(lag<0?lead:width))*ease(.48,.35,Math.abs(lag));
}
function flow(rank,buf,p,t){
 const {i,d,u,theta,outside}=p;
 const lag=fract(t-u+.5)-.5;
 const air=.5+.5*cos(2*tau*t-.7+sin(3*theta-2*tau*t)*.36);
 const tail=plume(u,t,rank===0?.175:.115,.016);
 const arc=plume(u,t,.055,.009);
 const echo=plume(u,t-.33,.071,.016)*(.58+.20*air);
 const head=Math.exp(-lag*lag*2300);
 const h=Math.max(0,d);
 const weave=sin(5*theta-tau*t*6)+.56*sin(8*theta-tau*t*7+.4);
 const wisp=n2(16*(u-t),h/15-t*2,16,2);
 if(rank===0){
   let band=Math.exp(-Math.abs(d-3.6-weave-3.2*wisp)/(5+2*air));
   let smoke=clamp((.16+tail*.72+echo*.3)*band*(1+wisp*.43)+head*.28*Math.exp(-h/16));
   put(buf,i,109+75*head,123+73*head,139+71*head,smoke*outside);
   return;
 }
 const violet=rank===3, amber=rank===4;
 const trail=tail+echo*(violet?.64:.37);
 const centre=2.8+weave*(violet?2.8:1.1)+air*.9;
 const wave=Math.exp(-Math.abs(d-centre)/(violet?3.9:3.05));
 const filament=Math.exp(-Math.abs(d-4.2+weave*3.8-air*2.6)/2.4);
 const broad=Math.exp(-h/(9+7*air+3*wisp))*(1+.3*wisp);
 const breath=violet?.12+.31*air:.056+.09*air;
 const fog=(breath+.86*trail)*broad;
 let light=clamp((.70*trail+.56*arc)*wave+head*.45*broad+
   filament*(violet?.44:.18)*trail);
 const a=clamp(fog+.76*light+.15*trail)*outside;
 if(amber)put(buf,i,255,143+109*light+10*head,15+133*light+69*head,a);
 else if(violet)put(buf,i,142+102*light,60+145*light+32*head,255,a);
 else put(buf,i,37+156*light+33*head,147+106*light,255,a*.94);
}
// A wrapped advected flame field. Low frequencies lift the plumes; two
// finer, independently travelling bands erode them into sparks and curls.
function fire(buf,p,t){
 const {i,d,u,s,theta,nx,ny,outside}=p;
 const h=Math.max(0,d);
 const transport=u+(nx*h*1.36+Math.max(-ny,0)*h*.22)/L;
 const drift=n2(transport*16,h/24-t*4,16,4);
 const curl=n2((transport+drift*.009)*32,h/16-t*4,32,4);
 let xx=transport+(drift*8.2+curl*5.1)*(.4+.6*ease(0,12,h))/L;
 let yy=h+curl*5.8+drift*2.4;
 let medium=n2(xx*64,yy/18-t*4,64,4);
 let fine=n2(xx*128,yy/8-t*8,128,8);
 let grain=n2(xx*256,yy/5-t*8,256,8);
 let breath=.10*Math.cos(theta*5+t*tau*2)+.075*Math.cos(theta*11-t*tau);
 const low=ny>.12?1-.36*ny:1;
 const height=low*(20+6.5*drift+5.1*curl+8.2*breath+2.6*cos(theta*4.0+2));
 const rough=medium*.4+fine*.21+grain*.092+curl*.23;
 let heat=clamp(.80-h/Math.max(9,height)+rough+.31*drift+breath*1.5);
 const gas=ease(.04,.56,heat)*(.61+.39*ease(.24,.76,heat));
 const flick=ease(.43,.96,heat);
 const bloom=Math.exp(-h/15)*(.51+.19*drift+.1*curl);
 const fire=clamp((heat-.07)*1.13);
 let red=239+16*gas;
 let green=13+19*fire+171*fire**2.2+32*flick;
 let blue=6+19*fire+68*(fire**4);
 const tail=plume(u,t,.117,.013);
 const flame=plume(u,t-.34,.068,.017);
 const head=plume(u,t,.043,.006);
 const presence=.53+.12*cos(3*theta-t*tau)+.09*sin(5*theta+t*tau)+.32*tail+.19*flame;
 const a=(bloom*.68+(1-bloom*.68)*gas*.98)*outside*ease(-5,0,d)*presence;
 const ridge=Math.exp(-Math.abs(d-3-1.6*sin(4*theta-5*t*tau))/3.9);
 const burn=clamp((tail+.37*flame)*ridge+.67*head*Math.exp(-h/12));
 put(buf,i,red+16*burn,lerp(green,245,burn),lerp(blue,179,burn),
   clamp(a+(.45*tail+.16*flame)*outside*Math.exp(-h/16)+burn*outside*.68));
}
module.exports={L,lookup,glow,fill,sample,flow,fire,ease};
