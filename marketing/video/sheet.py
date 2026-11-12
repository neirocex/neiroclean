import sys,glob
from PIL import Image
fs=sorted(glob.glob('test_*.jpg'),key=lambda f:float(f[5:-4]));ims=[Image.open(f).resize((270,480)) for f in fs]
W=Image.new('RGB',(270*5,480*((len(ims)+4)//5)));[W.paste(im,((i%5)*270,(i//5)*480)) for i,im in enumerate(ims)];W.save(sys.argv[1])
