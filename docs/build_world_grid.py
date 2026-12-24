"""Convert GIS polygons, elevations and vegetation samples into a projected game grid."""
import numpy as np, shapefile, glob, gzip, h5py
from scipy import ndimage as nd
from PIL import Image
N=3072
def source(name):
    return shapefile.Reader(glob.glob(name+'/*.shp')[0],encodingErrors='replace')
def coords(pts):
    xy=np.array(pts)
    return ((xy[:,0]+180)*N/360,(90-xy[:,1])*N/180)
def polygons(name,fn=lambda _:1):
    a=np.zeros((N,N),np.uint8)
    for s in source(name).iterShapeRecords():
        value=fn(s.record)
        if not value:continue
        shape=s.shape
        if not shape.points:continue
        x,y=coords(shape.points)
        ends=list(shape.parts)+[len(x)]
        rows={}
        for i,j in zip(ends,ends[1:]):
            # Even-odd fill across rings, with cell centers at half-integers.
            lo=np.ceil(y[i:j-1]-.5).astype(int)
            hi=np.ceil(y[i+1:j]-.5).astype(int)
            for l in np.where(lo!=hi)[0]:
                p=i+l
                r0,r1=sorted((lo[l],hi[l]))
                step=(x[p+1]-x[p])/(y[p+1]-y[p])
                for r in range(max(0,r0),min(N,r1)):
                    rows.setdefault(r,[]).append(int(np.floor(x[p]+(r+.5-y[p])*step+.5)))
        for r,cols in rows.items():
            cols.sort()
            for a0,a1 in zip(cols[::2],cols[1::2]):a[r,max(a0,0):min(N,a1)]=value
    print(name,np.count_nonzero(a),flush=True)
    return a
def rivers():
    a=np.zeros((N,N),np.uint8)
    for s in source('rivers_lake_centerlines').iterShapeRecords():
        rank=s.record['scalerank']
        if rank>4:continue
        shape=s.shape
        ends=list(shape.parts)+[len(shape.points)]
        for i,j in zip(ends,ends[1:]):
            x,y=coords(shape.points[i:j])
            n=np.ceil(np.maximum(abs(np.diff(x)),abs(np.diff(y)))*2).astype(int)
            t=np.r_[0,n.cumsum()]
            k=np.arange(t[-1]+1)
            xx=np.clip(np.interp(k,t,x).astype(int),0,N-1)
            yy=np.clip(np.interp(k,t,y).astype(int),0,N-1)
            a[yy,xx]=np.maximum(a[yy,xx],5-rank)
    return a
land=polygons("land")>0
lake=polygons("lakes")>0
ice=(polygons("glaciated_areas")|polygons("antarctic_ice_shelves_polys"))>0
bio=polygons("geography_regions_polys",lambda r:{'Desert':1,'Wetlands':2,'Delta':2,'Tundra':3}.get(r[0],0))
riv=rivers()
f=h5py.File('elev.grd')
z=nd.zoom(f['z'][:][::-1].astype('f')*.5,(N/1800,N/3600),order=1)
im=Image.open(glob.glob('NE/*/*.tif')[0])
q=(np.arange(N)+.5)/N
rgb=np.asarray(im)[(q*im.height).astype(int)[:,None],(q*im.width).astype(int)]
R,G,B=[nd.gaussian_filter(c.astype('f'),(2,1)) for c in rgb.transpose(2,0,1)]
lat=90-180*q[:,None]
lon=360*q[None,:]-180
# Maritime western Europe and the continental interiors have different tree lines.
regional=-6*np.exp(-((lon-7)/26)**2)+4.5*np.exp(-((lon+87)/31)**2)+3*np.exp(-((lon-129)/39)**2)
cold=abs(lat)+np.maximum(0,z-450)/76+regional*np.clip((lat-30)/20,0,1)+np.clip((B-G+15)*.16,-2,2)+1.2*np.sin(.29*lon+.18*lat)+.6*np.sin(.76*lon-.4*lat)
dry=(R-G)+(R-B)*.19
dry=nd.gaussian_filter(dry,2)
kind=np.ones_like(bio)
kind[(dry>1)&(cold<61)]=7
kind[(G-R>33)&(abs(lat)<25)]=6
kind[((dry>13)|(bio==1))&(cold<63)]=2
kind[(cold>63)|((bio==3)&(cold>56))|((cold>56)&(B>G-9))]=3
kind[(bio==2)&(cold<58)]=5
wet=((nd.maximum_filter(riv,(7,4))>=2)&(z<150)&(dry<-12)&(cold<50))
kind[wet]=5
kind[ice|(lat<-63)]=4
kind[~(land|ice)|lake]=0
# Main river channels use the same water cells as lakes.
channel=nd.maximum_filter(riv,(3,2))>=4
kind[channel&(kind!=0)&(z<650)]=8
z=np.where(kind==0,-np.minimum(z,0),np.maximum(z,0))
elev=np.clip(np.round(z/25),0,255).astype('u1')
print(np.bincount(kind.ravel()))
for name,lon,lt in [('China',113,29),('Sahara',10,25),('Amazon',-62,-4),('Tibet',87,31),('Amazon mouth',-51,0),('Greenland',-43,72),('Pantanal',-57,-17),('Australia',134,-24),('Europe',9,50),('Hawaii',-155.5,19.6),('Borneo',114,1)]:
    j,i=int((90-lt)/180*N),int((180+lon)/360*N)
    print(name,kind[j,i],z[j,i])
with gzip.open("WorldGrid.gz","wb",compresslevel=6) as out:
    out.write(b"NEX1"+N.to_bytes(4,"little")+kind.tobytes()+elev.tobytes())
