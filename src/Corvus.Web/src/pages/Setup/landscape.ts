export function paint(el: HTMLCanvasElement) {
 const c=el.getContext('2d');
 if (!c) return;
 const w=el.clientWidth,h=el.clientHeight,d=Math.min(1.75,devicePixelRatio);
 if (!w || !h) return;
 el.width=w*d;el.height=h*d;c.scale(d,d);
 let seed=33;
 const rand=()=>((seed=Math.imul(1664525,seed)+1013904223>>>0)/4294967296);
 const {sin,cos,exp,pow}=Math;
 for(let i=0;i<w*h/1700;i++){
   const x=w*rand(),y=h*rand(),r=rand()**4;
   c.fillStyle='rgba(221,233,246,'+(.1+.45*r)+')';c.beginPath();c.arc(x,y,.4+r*.65,0,7);c.fill();
 }
 // Cross sections of a silver ridge. Occlusion keeps distant lines behind the closer folds.
 for(let i=0;i<114;i++){
   const t=i/113;
   c.beginPath();
   for(let j=0;j<=w+3;j+=3){
     const x=j/w, u=2*x-1;
     const ridge=.19*exp(-pow((x-.1-.24*t)/.18,2))+.27*exp(-pow((x-.94+.42*t)/.19,2));
     let y=.798+t*.36-ridge*(.56+.44*cos(t*5))+.044*sin(x*12+t*6)+.018*cos(24*x-9*t)+.009*sin(35*x+6*t)+.005*cos(52*x-t*11);
     y-=u*u*.068;
     if(w<700)y=.76+(y-.65)*.7;
     c.lineTo(j,y*h);
   }
   c.lineTo(w,h+5);c.lineTo(0,h+5);c.closePath();
   c.fillStyle='#080a0d';c.fill();
   const strength=(.11+.36*exp(-pow((t-.14)/.098,2))+.13*exp(-pow((t-.54)/.12,2)))*(1-t*.8);
   c.strokeStyle='rgba(184,200,219,'+strength+')';c.lineWidth=.76;c.stroke();
 }
 const grain=document.createElement('canvas');grain.width=grain.height=170;
 const g=grain.getContext('2d')!;
 for(let i=0;i<8000;i++){g.fillStyle='rgba(255,255,255,'+rand()*.045+')';g.fillRect(rand()*170,rand()*170,1,1)}
 c.fillStyle=c.createPattern(grain,'repeat')!;c.fillRect(0,0,w,h)
}
