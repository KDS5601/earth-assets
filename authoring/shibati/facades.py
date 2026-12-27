# Local elevations with the outside face on -Y.
def facade(x,y,floor,w,d,tall,stories,az,style):
    global group
    frame(x,y,az)
    face=-d/2-.02
    dz=tall/stories
    bays=max(2,round(w/3.15)); dist=w/bays
    for j in range(stories):
        base=floor+j*dz
        for k in range(bays):
            xx=-w/2+dist*(k+.5)
            if j==0 and style==0:
                arch(xx,face-.025,base+.06,dist*.78,dz*.84)
            elif not j:
                window(xx,face-.08,base+dz*.42,dist*.79,dz*.81,5,'wood')
                B(xx,face-.26,base+.50,dist*.82,.46,.88,'honey')
                B(xx,face-.28,base+.97,dist*.87,.51,.08,'oak')
            else:
                window(xx,face-.07,base+dz*.51,dist*.79,dz*.65,6,'wood' if style else 'stoneLight')
        if style:
            for i in range(bays+1):
                xx=-w/2+i*dist
                B(xx,face-.17,base+dz/2,.22,.32,dz+.08,'beam')
                B(xx,face-.22,base+dz-.39,.46,.43,.22,'oak')
            for t in (.05,.92,1):
                B(0,face-.19,base+dz*t,w+.15,.3,.17,'beam')
            if j:
                B(0,face-.6,base+.06,w+.13,1.42,.21,'oak')
                rail(0,face-1.22,base+.15,w,.85,'beam')
                for i in range(2*bays+1):
                    xx=-w/2+i*dist*.5
                    bar((xx,face-.2,base-.71),(xx,face-1.12,base-.03),.067,'wood',6)
        elif j:
            B(0,face-.39,base+.07,w+.14,.96,.21,'stoneLight')
            rail(0,face-.8,base+.15,w,.81,'stone')
        if not j:
            B(0,face-.44,base+dz-.36,w+.15,1.14,.16,'tile')
            for k in range(int(w/.21)):
                xx=-w/2+.1+k*.21
                bar((xx,face-.015,base+dz-.03),(xx,face-1.03,base+dz-.3),.062,'tile3',6)
            for k in range(bays):
                xx=-w/2+dist*(k+.5)
                lamp(xx,face-.68,base+dz-1.06,.82)
                bar((xx,face-.68,base+dz-.99),(xx,face-.68,base+dz-.35),.015,'gold',5)
    if group.endswith('-front'):group=group[:-6]+'-rear'
    # Low-detail rear elevation was not visible in the photographs.
    frame(x,y,az+180)
    for j in range(stories):
        for k in range(bays):
            xx=-w/2+dist*(k+.5)
            window(xx,face,floor+dz*(j+.52),dist*.52,dz*.47,3)
    frame()
def endwall(x,y,floor,w,d,tall,stories,az,style):
    for side in [-1,1]:
        frame(x,y,az+side*90)
        y0=-w/2-.03
        if not style:brickwork(0,y0,floor+.20,d,tall-.38)
        for i in (-1,1):
            B(i*(d/2-.12),y0-.04,floor+tall/2,.26,.24,tall,'beam' if style else 'stone')
        for j in range(stories):
            h=tall/stories
            for i in (-1,1):
                if j==0 and not style:
                    arch(i*d*.205,y0-.035,floor+.12,min(d*.298,2.35),h*.81)
                else:window(i*d*.21,y0-.05,floor+(j+.5)*h,d*.27,h*.49,4)
        if style:
            B(0,y0-.15,floor+tall-.16,d+.1,.22,.25,'wood')
            B(0,y0-.15,floor+tall/2,d+.1,.18,.17,'beam')
    frame()
def clock(x,y,base):
    global group
    frame(x,y)
    for i in (-1,1):
        u=i*3.67
        for j in range(2):
            v=i*(2.19+2.82*j)
            window(v,-.07,2.11,2.61,3.04,5)
            B(v,-.19,2.15,.04,.06,2.9,'gold')
        window(u,-.1,6.10,4.69,2.52,9)
        rail(u,-.48,4.64,4.88,.81,'wood')
        B(u,-.30,4.62,5.06,.61,.19,'stoneLight')
        for side in (-1,1):
            B(u+side*2.48,-.09,6.14,.31,.23,3.51,'stone')
        B(u,-.15,7.78,5.45,.45,.17,'stoneLight')
        B(u,-.44,3.92,5.88,1.11,.2,'beam')
        for j in range(28):
            xx=u+(j-13.5)*.207
            bar((xx,-.03,4.27),(xx,-1,3.96),.07,'tile',6)
    for j in range(6):
        B(0,-.29,base+.09+j*.15,2.1-j*.11,.36,.15,'stone')
    B(0,-.89,6.13,1.40,.17,3.41,'ink')
    for i,ch in enumerate('山下半城'):
        label(ch,0,-.996,7.26-.76*i,.59)
    group='28_Clock_dial'
    # Concentric chapter rings, short minute ticks, longer markers and the two hands.
    for radius in (.493,.687):
        for n in range(48):
            t=pi*n/24;u=pi*(n+1)/24
            bar((radius*sin(t),-1.106,8.9+radius*cos(t)),(radius*sin(u),-1.106,8.9+radius*cos(u)),.009,'ink',5)
    for n in range(60):
        t=pi*n/30
        bar((.71*sin(t),-1.108,8.9+.71*cos(t)),(.756*sin(t),-1.108,8.9+.756*cos(t)),.008,'ink',4)
    for q in (-1,1):
        B(.927*q,-1.034,8.90,.052,.084,1.88,'grout')
        B(0,-1.034,8.90+q*.93,1.88,.084,.052,'grout')
    bar((0,-1.025,8.9),(0,-1.06,8.9),.84,'ink',48)
    bar((0,-1.06,8.9),(0,-1.094,8.9),.763,'ivory',48)
    for n in range(12):
        t=2*pi*n/12
        bar((sin(t)*.59,-1.113,8.9+cos(t)*.59),(sin(t)*.728,-1.113,8.9+cos(t)*.728),.024,'ink',6)
    for t,r in [(1.53,.61),(2.25,.44)]:
        bar((-.083*sin(t),-1.135,8.9-.083*cos(t)),(r*sin(t),-1.135,8.9+r*cos(t)),.037,'ink',6)
    bar((0,-1.127,8.9),(0,-1.151,8.9),.068,'gold',12)
    group='29_Shopfronts'
    B(-3.55,-.93,3.55,4.69,.16,.67,'umber')
    label('十八梯',-3.55,-1.03,3.55,.45,'lamp')
    B(3.55,-.93,3.55,4.69,.16,.67,'wine')
    label('山城',3.55,-1.03,3.55,.45,'ivory')
    for u in (-4.99,-2.02,2.02,4.99):lamp(u,-1.01,3.28,.68)
    frame()
def sign(x,y,z):
    frame(x,y)
    for u in (-.59,.59):
        B(u,-.177,z,.063,.09,4.9,'bronze')
        B(u*1.082,-.17,z,.04,.11,4.91,'gold')
        for j in range(23):
            h=z-2.26+j*.204
            bar((u,-.198,h),(u,-.243,h),.061,'gold',12)
            ell(u,-.248,h,.052,.056,.052,'lamp',16,9)
    for t in (-1,1):
        B(0,-.195,z+2.40*t,1.3,.09,.073,'bronze')
        for i in range(5):ell(-.42+i*.21,-.235,z+2.4*t,.053,.056,.053,'lamp',16,9)
    wall(0,z-2.38,0,[(-.67,0),(0,-.6),(.67,0)],.34,'ink')
    wall(0,z+2.38,0,[(-.67,0),(.67,0),(0,.58)],.34,'ink')
    for t in [-1,1]:
        for j in [-1,1]:
            bar((j*.67,-.18,z+2.385*t),(0,-.18,z+2.97*t),.04,'gold',6)
        for i in range(1,6):
            for j in [-1,1]:
                ell(.63*j*i/6,-.225,z+t*(2.97-.58*i/6),.044,.04,.044,'lamp',14,8)
    for sgn in (-1,1):
        for k in range(-2,3):
            ell(k*.14,-.22,z+sgn*(2.707-.103*abs(k)),.039,.039,.039,'lamp',14,7)
    for j,ch in enumerate('山城美食'):
        h=z+1.786-1.19*j
        B(0,-.178,h,1.071,.043,1.107,'shadow')
        for sgn in (-1,1):
            B(.529*sgn,-.205,h,.019,.025,1.09,'bronze')
            B(0,-.205,h+.535*sgn,1.059,.025,.018,'bronze')
        label(ch,0,-.225,h,.833,'ivory')
        if j!=3:
            r=z+1.19-1.19*j
            B(0,-.194,r,1.16,.061,.094,'bronze')
            for k in range(-3,4):
                ell(k*.145,-.24,r,.038,.042,.038,'lamp',14,7)
    for h in (z-1.63,z+1.63):B(-1.01,.12,h,2.03,.13,.12,'bronze')
    frame()
def vent(x,y,z):
    for j in range(6):B(x,y-.55,z-.27+j*.10,1.02,.065,.07,'ink')
def stall(x,y,z,index):
    frame(x,y)
    material=['awning','teal','awning'][index+1]
    for a in (-1,1):
        for y0 in (-.77,.77):B(1.15*a,y0,z+1.60,.08,.08,1.32,'oak')
        v=[(xx,yy,z+zz) for xx,yy,zz in [(-1.31,0,2.71),(1.31,0,2.71),(1.31,a*1.19,2.30),(-1.31,a*1.19,2.30)]]
        geo(v+[(xx,yy,zz-.07) for xx,yy,zz in v],boxfaces if a<0 else [f[::-1] for f in boxfaces],material)
        B(0,a*1.19,z+2.21,2.63,.06,.18,'paper')
        for k in range(9):B((k-4)*.293,a*1.22,z+2.208,.18,.044,.18,material)
    B(0,-.43,z+1.02,2.60,1.1,.13,'honey')
    B(0,-.85,z+.58,2.17,.06,.66,'amber' if index<1 else 'wine')
    B(0,-1.31,z+2.34,2.03,.145,.43,'ink')
    label(['老烧饼','蜀锦','小食'][index+1],0,-1.396,z+2.34,.30,'ivory')
    for i in range(5):
        x1=(i-2)*.43
        B(x1,-.48,z+1.12,.39,.51,.06,'paper')
        for j in [-1,0,1]:ell(x1+.042*j,-.50+j*.134,z+1.21,.092,.075,.094,rng.choice(['amber','terracotta','ivory']),7,4)
    frame()
def gallery(x,y,z,w):
    frame(x,y+w/2,-90)
    rail(0,-.02,z,w,1.09,'wood')
    B(0,0,z+3.04,w+.43,.38,.35,'beam')
    B(0,0,z+2.83,w+.28,.14,.09,'honey')
    for n in range(6):
        u=-w/2+(n+.5)*1.54
        for j in [-1,1]:
            B(u+.50*j,0,z+2.65,.07,.11,.36,'wood')
            B(u+.49*j,0,z+2.49,.51,.12,.07,'wood')
        # Repeating stepped fretwork under the eaves.
        for j in range(4):
            q=u+(j-1.5)*.31
            B(q,-.13,z+2.665,.328,.038,.029,'screen')
            B(q-.134,-.135,z+2.74,.026,.04,.172,'screen')
            B(q+.075,-.135,z+2.728,.026,.038,.137,'screen')
        for k in range(3):
            B(u,-.105,z+.96+k*.106,1.59,.093,.045,'wood')
    for u in (-4.34,4.34):
        bar((u,-.23,z-7.38),(u,-.23,z-.36),.229,'oak',18,.18)
        for v in (-.68,-.47,-6.94,-7.15):
            bar((u,-.23,z+v),(u,-.23,z+v+.104),.237,'beam',18)
    for q in range(54):
        B(-4.64+q*.175,-.19,z-.171,.162,.073,.367,'wood' if q%4 else 'beam')
    for i in range(7):
        u=-w/2+i*1.54
        B(u,0,z+2.84,.61,.42,.18,'wood')
        B(u,0,z+2.64,.47,.37,.18,'wood')
        B(u,0,z-.19,.32,3.06,.29,'beam')
        bar((u,1.19,z-1.94),(u,-.22,z-.23),.145,'wood',8)
        for j in [-1,1]:bar((u,0,z+2.34),(u+j*.44,0,z+2.91),.057,'oak',6)
    frame()
def cliff(x,y,z,w,d,h):
    global group
    # Sandstone strata on the visible side of the cliff in the gallery view.
    frame(x,y,-90)
    nx,nz=74,43
    grid=[]
    for j in range(nz+1):
        for i in range(nx+1):
            u=d*(i/nx-.5);v=h*j/nz
            grid.append((u,.60+.44*sin(v*2.22)+.31*sin(u*2+v*.5)+.34*sin(u*.65)+rng.uniform(-.052,.052)+.08*sin(5*u+v*2),z+v))
    for j in range(nz):
        for i in range(nx):
            k=(nx+1)*j+i;col='rock'+str((j//3+1)%5)
            geo([grid[k],grid[k+1],grid[k+nx+2],grid[k+nx+1]],[(0,1,2),(0,2,3)],col)
    group='14_Cliff'
    B(0,5.87,z+h/2,d+.39,8.55,h,'rock1')
    B(0,3.65,z+7.12,d+.31,8.0,.42,'rock0')
    for t in (-1,1):
        for i in range(8):
            ell(t*(d/2-.22),2.1,z+.64+i*.81,.55,2.4,.9,'rock'+str(i%5),8,4,.16,False)
    group='30_Plaque'
    B(.25,-.51,z+1.55,4.9,.54,3.10,'stoneLight')
    B(.25,-.52,z+3.12,5.15,.74,.17,'ivory')
    B(.25,-.81,z+1.58,4.3,.054,2.61,'stone')
    B(.25,-.85,z+1.58,4.14,.05,2.45,'stoneLight')
    for i,ch in enumerate('十八梯赋'):label(ch,1.57,-.905,z+2.42-.318*i,.262,'ink')
    # Relief border and recessed rows suggest the panel without inventing a transcription.
    for i in range(37):
        u=-2.23+i*.138
        bar((u,-.89,z+3.09),(u,-.535,z+3.19),.063,'stoneLight',8)
    for t in [-1,1]:
        B(.25+t*1.86,-.883,z+1.75,.042,.041,1.96,'grout')
        B(.25,-.883,z+1.75+t*.98,3.73,.041,.042,'grout')
        for k in range(22):
            u=-1.44+.157*k
            B(u,-.902,z+1.75+t*.93,.11,.024,.027,'grout')
            B(u+.042,-.902,z+1.75+t*.895,.026,.023,.078,'grout')
    for k in range(15):
        u=-1.35+k*.19
        for i in range(12-(k%4)):
            B(u,-.886,z+2.49-.118*i,.064,.024,.066,'stone' if (k+i)%3 else 'grout')
    group='31_Cliff_fence'
    for k in range(41):
        B(-4+k*.2,-1.48,z+.59,.075,.085,1.15,'oak')
    for n in range(11):
        u=-4.3+.85*n
        ell(u,-.995,z+.31,.74,.421,.31,'leaves'+str(rng.randrange(5)),7,5,.25,False)
    for i in range(6):
        B(-4+i*1.6,-1.48,z+.60,.12,.12,1.20,'wood')
    for t in (.26,1.09):B(0,-1.48,z+t,8,.11,.10,'wood')
    frame()
def tree(x,y,z,height,wide):
    ell(x,y,z+.15,1.37,1.19,.27,'stone',10,3,.06,False)
    bar((x,y,z),(x+.15,y,z+height*.68),.27,'bark',9,.14)
    for j in range(12):
        angle=2*pi*j/12
        rr=wide*(.69 if j%3 else .31)
        px=x+rr*cos(angle);py=y+rr*sin(angle);pz=z+height*(.75+rng.uniform(-.075,.06))+(wide-rr)*.58
        bar((x+.13,y,z+height*.46),(px,py,pz),.123,'bark',6,.068)
        ell(px,py,pz,wide*.37,wide*.36,wide*.35,'leaves'+str(j%4),9,6,.16,False)
        for i in range(10):
            a=rng.uniform(0,2*pi);r=wide*rng.uniform(.15,.38)
            ell(px+r*cos(a),py+r*sin(a),pz+rng.uniform(-.23,.72),wide*.18,wide*.15,wide*.15,'leaves'+str(rng.randrange(6)),7,4,.26,False)
def rails(x):
    for s in (-1,1):
        for i in range(18):
            u=s*5.58;y=-18+i*5/17;z=4.50-.18*i
            B(u,y,z+.45,.114,.12,1.06,'wood')
        bar((u,-18,5.52),(u,-13,2.46),.095,'beam')
        for j in range(2):
            frame(s*5.57,-11.96+j*2.11,90)
            rail(0,0,1.44,2.09,.95)
        frame()
    B(0,2,-1.66,45.4,45.4,.29,'base')
    B(0,2,-1.85,45,45,.12,'bronze')
    B(0,2,-2.03,45.25,45.25,.25,'base')
def street(i):
    frame()
    for idx in range(8):
        B(0,-3+idx*.375+.04,1.44-.18*idx+.014,13.85,.085,.049,'stoneLight')
        B(0,-3+(idx+1)*.375,1.44-.18*idx-.04,13.85,.066,.074,'grout')
    for idx in range(17):
        B(0,-18+(idx+.94)*5/17,4.50-.18*(idx+1)+.025,11.17,.055,.050,'stoneLight')
    # low zigzag parapets across the slopes and dressed stone at the cut edge
    for sign in (-1,1):
        B(14.05*sign,-13.16,4.72,16.85,.33,.45,'stone')
        B(14.05*sign,-13.16,5.05,16.94,.44,.21,'stoneLight')
        B(14*sign,-13.11,5.46,16.75,.12,.056,'wood')
        for j in range(8):
            B((6+j*2.23)*sign,-13.11,5.25,.13,.13,.62,'wood')
        for j in range(9):
            B(6*sign,-3+j*3/8,1.93-.18*j,.135,.13,1.09,'wood')
        bar((6*sign,-3,2.49),(6*sign,0,1.05),.085,'beam')
    for j in range(9):
        for k in range(25):
            B((k-12)*1.8,-20.51,-1.16+j*.66,1.786,.075,.638,['rock0','rock1','rock2','rock4'][rng.randrange(4)])
    B(0,-20.55,4.45,45.1,.16,.19,'stoneLight')
    for side in [-1,1]:
        for j in range(8):
            for k in range(5):
                B(side*22.5,-19.75+k*1.5,-1+j*.724,.10,1.485,.71,'rock'+str(rng.randrange(4)))
        for k in range(5):
            B(side*22.53,-12+k*2,-.03,.12,1.97,2.80,'rock'+str(rng.randrange(4)))
    # aproned stone tree bed, four little stools and a narrow service table
    for px,py,w,d in [(4.18,-5.75,2.7,2.65),(-5,-5.23,1.44,2.40)]:
        B(px,py,1.70,w,d,.48,'stone')
        B(px,py,1.97,w+.18,d+.18,.15,'stoneLight')
        B(px,py,2.08,w-.19,d-.19,.16,'soil')
        for idx in range(17):
            t=2*pi*idx/17
            ell(px+(w*.5-.28)*sin(t),py+(d*.5-.27)*cos(t),2.34,.39,.30,.37,'leaves'+str(rng.randrange(5)),7,4,.21,False)
    for u in [1.0,1.75,2.5,3.25]:
        for dx in [-.119,.119]:
            for dy in [-.13,.13]: B(u+dx,-11.01+dy,1.67,.058,.05,.43,'red')
        B(u,-11.01,1.89,.35,.36,.065,'vermilion')
    # timber frame and vents on the side wall of the elevated gallery
    for j in range(5):
        B(14.96+j*1.65,-13.01,10.52,.176,.16,3.29,'beam')
    for j in range(4):
        window(15.83+j*1.64,-13.04,10.56,1.3,2.12,4,'wood')
    for h in (8.93,11.99):
        B(18.45,-13,h,7.2,.33,.28,'beam')
    for j in range(6):
        B(22.03,-12.8+j*1.87,10.5,.11,.16,3.6,'beam')
        for z in (9.60,10.57,11.55):
            B(22.06,-8.07,z,.11,9.8,.08,'wood')
    # recessed frames and shaded shop counters along the plaza
    for yy in (.1,3.26,6.42):
        B(-6.63,yy,.46,.62,2.16,.91,'wood')
        B(-6.58,yy,.96,.88,2.28,.13,'honey')
        for j in range(4):B(-6.18,yy+(j-1.5)*.49,.48,.07,.4,.62,'oak')
        for j in range(7):
            bar((-6.56,yy+(j-3)*.26,1.025),(-6.56,yy+(j-3)*.26,1.23),.084,'terracotta',8,.06)
    for x in [-5.92,6.2]:
        for y in [.36,8.47]:
            B(x,y,.29,1,1,.58,'stone')
            B(x,y,.59,1.2,1.2,.15,'stoneLight')
            for j in range(8):
                ell(x+rng.uniform(-.4,.4),y+rng.uniform(-.36,.36),.96+rng.random()*.3,.32,.32,.43,'leaves'+str(rng.randrange(6)),8,4,.17,False)
    for x in [-4.16,-.17,4.43]:
        B(x,8.55,.66,2.08,.46,.115,'honey')
        for j in [-1,1]:
            B(x+.75*j,8.55,.346,.10,.30,.6,'beam')
    # lower gable fretwork
    for x in [-2.975,3.675]:
        for j in range(-5,6):
            ht=1.18-abs(j)*.185
            B(x+.475*j,9.79,8.16+ht*.5,.065,.12,ht,'wood')
        B(x,9.78,8.08,5.54,.14,.105,'wood')
    # side of the sandstone mass and the parapet
    for idx in range(14):
        for k in range(7):
            B(22.46,-12.2+k*1.38,1.75+idx*.5,.12,1.37,.49,'rock'+str(rng.randrange(5)))
            B(12.49+k*1.51,-13.005,1.75+idx*.5,1.5,.13,.49,'rock'+str(rng.randrange(5)))
    for x in (7.3,21.25):
        for j in range(5):
            ell(x,-15.6+.65*j,4.97,.90,.72,.51,'leaves'+str(rng.randrange(5)),8,5,.2,False)
    # supports from both arcades to the lantern hanging wires
    for u in (-6.53,6.83):
        for y in [-.25,4.4,8.12]:
            B(u,y,2.92,.129,.129,5.84,'wood')
            B(u,y,5.83,.25,.25,.16,'bronze')
        B(u,3.94,5.77,.134,8.72,.14,'wood')
        for row in range(10):
            bar((u,row*.93-.25,5.78),(u,row*.93-.25,5.31+.34*cos(.64*row)),.024,'ink',6)
