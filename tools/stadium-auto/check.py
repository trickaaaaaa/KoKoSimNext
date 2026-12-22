#!/usr/bin/env python3
"""受け取った球場OBJを、取り込む前に依頼どおりか測る（run.py から呼ぶ。単独でも使える）。

    python3 -I tools/stadium-auto/check.py <obj> <左翼> <右翼> <中堅> <モデルのフェンス高> [三角形の上限]
終了コード: 0＝合格／1＝不合格（NG の行がそのまま手直しの依頼文になる）
"""
import sys,math,os,importlib.util
R=os.path.join(os.path.dirname(os.path.abspath(__file__)),'..','stadium-import.py')
s=importlib.util.spec_from_file_location('si',R);si=importlib.util.module_from_spec(s);s.loader.exec_module(si)
src=sys.argv[1];L,Rr,C,H=map(float,sys.argv[2:6]);lim=int(sys.argv[6]) if len(sys.argv)>6 else 60000
V,G,_=si.parse_obj(src);M=si.parse_mtl(src[:-3]+'mtl');ng=0
def rep(ok,m):
    global ng;ng+=not ok;print('OK ' if ok else 'NG ',m)
n=sum(map(len,G.values()));rep(n<=lim,f'三角形 {n} / 上限 {lim}')
rep(all(m['d']>=1 for m in M.values()),f'半透明なし（材質 {len(M)}）')
used={m for f in G.values() for m,_ in f};rep(used<=set(M),f'材質の未定義なし {used-set(M)}')
def box(g):
    P=[V[i] for _,f in G[g] for i in f];return [(min(p[k] for p in P),max(p[k] for p in P)) for k in range(3)]
need='turf_base infield_brown outfield_fence infield_wall backstop_frame batters_eye scoreboard_body infield_seats outfield_seats foul_poles light_towers home_plate first_base second_base third_base pitcher_plate field_lines'.split()
rep(all(g in G for g in need),f'部位名 不足={[g for g in need if g not in G]}')
for g,x,z in(('home_plate',0,0),('first_base',19.4,19.4),('second_base',0,38.79),('third_base',-19.4,19.4)):
    b=box(g);cx,cz=[(b[k][0]+b[k][1])/2 for k in(0,2)];rep(math.hypot(cx-x,cz-z)<.4,f'{g} 中心=({cx:.2f},{cz:.2f}) 期待=({x},{z})')
b=box('pitcher_plate');rep(abs(b[2][0]-18.44)<.05,f'投手板の前縁 z={b[2][0]:.3f}')
b=box('outfield_fence');rep(abs(b[1][1]-H)<.15 and abs(b[1][0])<.05,f'フェンス高 {b[1][0]:.2f}〜{b[1][1]:.2f}')
# 各方位の光線と、フェンスの三角形（水平面 y=1）の交差で内面の距離を出す
def ray(g,th,y=1.0):
    dx,dz=math.sin(th),math.cos(th);best=None
    for _,f in G[g]:
        t=[V[i] for i in f];q=[]
        for a,c in((0,1),(1,2),(2,0)):
            p,r=t[a],t[c]
            if (p[1]-y)*(r[1]-y)<0:
                k=(y-p[1])/(r[1]-p[1]);q.append((p[0]+k*(r[0]-p[0]),p[2]+k*(r[2]-p[2])))
        if len(q)<2: continue
        (x1,z1),(x2,z2)=q[:2];s1=x1*dz-z1*dx;s2=x2*dz-z2*dx
        if s1*s2>0 or s1==s2: continue
        k=s1/(s1-s2);d=(x1+k*(x2-x1))*dx+(z1+k*(z2-z1))*dz
        if d>0 and(best is None or d<best): best=d
    return best
for deg in(-44.9,-30,-22.5,-10,0,10,22.5,30,44.9):
    th=math.radians(deg);W=Rr if deg>0 else L;e=W+(C-W)*math.cos(2*th);d=ray('outfield_fence',th)
    rep(d is not None and abs(d-e)<.6,f'フェンス θ={deg:+.1f}° 実測={d and round(d,2)} 期待={e:.2f}')
bad={}
for g,fs in G.items():
    for _,f in fs:
        c=si.centroid([V[i] for i in f]);r=math.hypot(c[0],c[2]);th=math.atan2(c[0],c[2])
        if c[1]>3 and abs(th)<math.radians(44) and 5<r<L-3: bad[g]=bad.get(g,0)+1
rep(not bad,f'フィールド上空の構造物 {bad}')
# 対決画面（投手の後ろ→本塁）で打者の真後ろに来る縦の支柱
mid=[f for _,f in G.get('backstop_frame',[]) if all(abs(V[i][0])<2.9 for i in f)
     and max(V[i][1] for i in f)-min(V[i][1] for i in f)>1.0]
rep(not mid,f'本塁の真後ろ（x=-3〜+3m）に backstop_frame の縦の支柱がない（該当 {len(mid)} 面）')
# 芝・人工芝の色が緑に見えるか（岡山のファウルゾーンが青みがかった灰色で届いた・2026-12-22）
import colorsys
gray=[]
low=[g for g in G if max(V[i][1] for _,f in G[g] for i in f)<.3]   # 地面の部位（foul_turf など名前は自由）
for m in sorted({m for g in low for m,_ in G[g]}):
    if any(k in m.lower() for k in ('turf','grass','lawn','carpet')):
        h,l,sat=colorsys.rgb_to_hls(*M[m]['Kd'])
        hsv=colorsys.rgb_to_hsv(*M[m]['Kd'])[1]
        if hsv>=.3 and (h*360<50 or h*360>330): continue   # 赤茶色の人工芝（走路・アンツーカー）
        if not(60<=h*360<=130 and hsv>=.3): gray.append('%s=#%02x%02x%02x'%((m,)+tuple(round(x*255) for x in M[m]['Kd'])))
rep(not gray,f'グラウンドの芝・人工芝の色が芝らしい緑（青み・灰色がかったもの {gray}）')
print('部位:',' '.join(f'{g}({len(f)})' for g,f in G.items()));print('結果:','合格' if not ng else f'不合格 {ng}件');sys.exit(ng>0)
