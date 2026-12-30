"""Linear radiance of the C062 insert, sampled continuously in local coordinates.
All camera bloom and reflected light are left to the renderer."""
import numpy as np

POWER=12.0
ORIGIN=(43.265,14.174,13.427)

def sat(a):return np.clip(a,0.,1.)
def ease(x):
    x=sat(x)
    return x*x*(3.-2.*x)
def linear(x):return np.where(x<=.04045,x/12.92,((x+.055)/1.055)**2.4)
def code(x):
    x=sat(x)
    return np.uint8(.5+255*np.where(x<=.0031308,x*12.92,1.055*x**(1./2.4)-.055))

def distance(col,row):
    # Distance to the nearest solid land around each opening in the unrolled skin.
    pattern=np.array([list(x) for x in SLOTS])=='#'
    i=np.floor(col).astype('i');j=np.floor(row).astype('i')
    def void(x,y):
        return (x>=0)&(y>=0)&(x<pattern.shape[1])&(y<pattern.shape[0])&pattern[y%pattern.shape[0],x%pattern.shape[1]]
    best=np.full_like(col,1.)
    for a in range(-1,2):
        for b in range(-1,2):
            dx=np.maximum(abs(i+a+.5-col)-.5,0.)
            dy=np.maximum(abs(j+b+.5-row)-.5,0.)
            best=np.minimum(best,np.where(void(i+a,j+b),1.,dx*dx+dy*dy))
    return np.sqrt(best)

def build_field(I,K,uvw,normal,base,orm,emis,h):
    # A smooth lamp behind actual apertures. No grid, arcs or pattern on the emitter.
    inside=(I==146)|(I==147)|((I==145)&(K==29))
    old=(~inside)&(emis.max(axis=2)>0)
    emis[old]=code(linear(emis[old].astype('f')/255.)*(.596/POWER))
    if not inside.any():return
    base[inside]=np.asarray([10,32,60],np.uint8)
    orm[inside,1]=111
    orm[inside,2]=0
    h[inside]=0.
    # Keep the collector's running lamps independent of the portal.
    emis[inside]=code(np.array([.016,.697,2.374])/POWER)
    emis[I==147]=code(np.array([.944,4.57,7.992])/POWER)
    dome=(K==26)&(I==146)
    if not dome.any():return
    # Recover the curved coordinate omitted by planar UV projection so that
    # irradiance stays continuous across the front, side and zenith islands.
    p=np.stack([x[dome]-offset for x,offset in zip(uvw,ORIGIN)])
    n=np.stack([x[dome] for x in normal])
    axis=np.argmax(abs(n),axis=0)
    ii=np.arange(len(axis))
    p[axis,ii]=0.
    p[axis,ii]=np.sign(n[axis,ii])*np.sqrt(np.maximum(9.146**2-(p*p).sum(0),0.))
    x,y,z=p
    col=(np.degrees(np.arctan2(y,x))+89.22)*(len(SLOTS[0])/178.44)
    row=(np.degrees(np.arctan2(z,np.hypot(x,y)))-.31)*(len(SLOTS)/73.6)
    # Only a soft falloff under the metal lip and a broad polar gradient.
    t=ease((distance(col,row)+.081)/.636)
    zenith=ease(z/9.146)
    red=.016+.448*t*t+.073*zenith
    green=.884+2.12*t*t+.339*zenith
    blue=3.687+3.71*t+.523*zenith
    emis[dome]=code(np.stack([red,green,blue],axis=-1)/POWER)

# One unrolled stencil for the entire front, from lower lip to crown.
# Each # is an actual aperture. The two halves do not mirror one another.
SLOTS=(
    '.#......#......#......#..',
    '.#..#...#..##..#....###..',
    '.#..#...#...#..####.#....',
    '.####.#.#####.....#.####.',
    '......#.......###.#......',
    '.###..####.#..#...###..#.',
    '.#.......#.####.#......#.',
    '.#...###.#......#...####.',
    '.###.#...###....#.#.#....',
    '.....#.....#.####.#......',
    '.....#.....#......####...',
)
