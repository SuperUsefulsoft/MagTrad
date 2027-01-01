# Makes the model that fills in drawings from lama_large_512px.ckpt (huggingface.co/dreMaz/AnimeMangaInpainting, MIT; LaMa itself: github.com/advimman/lama, Apache 2.0).
# DirectML cannot multiply tensors of more than 4 dimensions (onnxruntime issue 33549), which the usual exports do for their Fourier transform. This one never needs more than 4.
import torch,torch.nn as nn,torch.nn.functional as F,math,sys,numpy as np
S=512;N=S//8
k=torch.arange(N).double();a=2*math.pi*torch.outer(k,k)/N;C,Sn=torch.cos(a)/math.sqrt(N),torch.sin(a)/math.sqrt(N);H=N//2+1
w2=torch.full((H,),2.);w2[0]=w2[-1]=1
class FU(nn.Module):
    def __init__(s,c):
        super().__init__();s.conv_layer=nn.Conv2d(2*c,2*c,1,bias=False);s.bn=nn.BatchNorm2d(2*c)
        for n,v in dict(c=C,s=Sn,cw=C[:,:H],sw=Sn[:,:H],iw=C[:H]*w2[:,None],jw=Sn[:H]*w2[:,None]).items():s.register_buffer(n,v.float().clone(),persistent=False)
    def forward(s,x):
        r,i=x@s.cw,-(x@s.sw);r,i=s.c@r+s.s@i,s.c@i-s.s@r
        y=F.relu(s.bn(s.conv_layer(torch.cat([r,i],1))));r,i=torch.chunk(y,2,1)
        r,i=s.c@r-s.s@i,s.c@i+s.s@r
        return r@s.iw-i@s.jw
class Spec(nn.Module):
    def __init__(s,i,o):
        super().__init__();s.conv1=nn.Sequential(nn.Conv2d(i,o//2,1,bias=False),nn.BatchNorm2d(o//2),nn.ReLU());s.fu=FU(o//2);s.conv2=nn.Conv2d(o//2,o,1,bias=False)
    def forward(s,x):x=s.conv1(x);return s.conv2(x+s.fu(x))
def cv(i,o,k,st,p):return nn.Conv2d(i,o,k,st,p,bias=False,padding_mode='reflect') if p else nn.Conv2d(i,o,k,st,0,bias=False)
class FFC(nn.Module):
    def __init__(s,i,o,k,st=1,p=0,gi=0,go=0):
        super().__init__();s.gi,s.go=gi,go
        s.convl2l=cv(i-gi,o-go,k,st,p)
        if go:s.convl2g=cv(i-gi,go,k,st,p)
        if gi:s.convg2l=cv(gi,o-go,k,st,p);s.convg2g=Spec(gi,go)
class Act(nn.Module):
    def __init__(s,*a,**b):
        super().__init__();s.ffc=FFC(*a,**b);o=a[1];s.bn_l=nn.BatchNorm2d(o-s.ffc.go)
        if s.ffc.go:s.bn_g=nn.BatchNorm2d(s.ffc.go)
    def forward(s,x):
        l,g=x if isinstance(x,tuple) else (x,None);f=s.ffc
        ol=f.convl2l(l)+(f.convg2l(g) if f.gi else 0)
        if not f.go:return F.relu(s.bn_l(ol))
        og=f.convl2g(l)+(f.convg2g(g) if f.gi else 0);return F.relu(s.bn_l(ol)),F.relu(s.bn_g(og))
class Res(nn.Module):
    def __init__(s):super().__init__();s.conv1=Act(512,512,3,1,1,gi=384,go=384);s.conv2=Act(512,512,3,1,1,gi=384,go=384)
    def forward(s,x):l,g=s.conv2(s.conv1(x));return x[0]+l,x[1]+g
class Cat(nn.Module):
    def forward(s,x):return torch.cat(x,1)
def up(i,o):return [nn.ConvTranspose2d(i,o,3,2,1,1),nn.BatchNorm2d(o),nn.ReLU()]
class Net(nn.Module):
    def __init__(s):
        super().__init__();s.model=nn.Sequential(nn.ReflectionPad2d(3),Act(4,64,7),Act(64,128,3,2,1),Act(128,256,3,2,1),Act(256,512,3,2,1,go=384),*[Res() for _ in range(18)],Cat(),*up(512,256),*up(256,128),*up(128,64),nn.ReflectionPad2d(3),nn.Conv2d(64,3,7),nn.Sigmoid())
    def forward(s,image,mask):return s.model(torch.cat([image*(1-mask),mask],1))
def load(path):
    d=torch.load(path,map_location='cpu',weights_only=True)['gen_state_dict'];n=Net()
    for q in list(d):
        # The original has real and imaginary parts next to each other. Here all real ones come first.
        if '.fu.' in q and d[q].dim()>0:
            c=d[q].shape[0];o=torch.cat([torch.arange(0,c,2),torch.arange(1,c,2)]);d[q]=d[q][o]
            if d[q].dim()==4:d[q]=d[q][:,o]
    print(n.load_state_dict(d,strict=True));return n.eval()
if __name__=='__main__':
    n=load(sys.argv[1])
    f=FU(4);x=torch.randn(1,4,N,N);r=torch.fft.rfft2(x,norm='ortho');a=x@f.cw;b=-(x@f.sw);print('transform',(f.c@a+f.s@b-r.real).abs().max().item(),(f.c@b-f.s@a-r.imag).abs().max().item())
    y=torch.fft.irfft2(r,s=(N,N),norm='ortho');p,q=f.c@r.real-f.s@r.imag,f.c@r.imag+f.s@r.real;print('and back',(p@f.iw-q@f.jw-y).abs().max().item())
    im=torch.rand(1,3,S,S);m=(torch.rand(1,1,S,S)>.8).float()
    torch.onnx.export(n,(im,m),sys.argv[2],input_names=['image','mask'],output_names=['output'],opset_version=17,dynamo=False,do_constant_folding=True)
    import onnx,onnxruntime as ort;from onnx import numpy_helper as h,helper
    from onnxscript import optimizer;g=optimizer.optimize(onnx.shape_inference.infer_shapes(onnx.load(sys.argv[2])));keep=[];casts=[]
    for t in g.graph.initializer:
        v=h.to_array(t)
        if v.dtype==np.float32 and v.size>1000:
            keep.append(h.from_array(v.astype(np.float16),t.name+'_h'));casts.append(helper.make_node('Cast',[t.name+'_h'],[t.name],to=1))
        else:keep.append(t)
    del g.graph.initializer[:];g.graph.initializer.extend(keep);nodes=casts+list(g.graph.node);del g.graph.node[:];g.graph.node.extend(nodes)
    onnx.checker.check_model(g);onnx.save(g,sys.argv[2])
    i=onnx.shape_inference.infer_shapes(g);print('most dimensions',max(len(v.type.tensor_type.shape.dim) for v in i.graph.value_info),{x.op_type for x in g.graph.node},len(g.graph.node))
    o=ort.InferenceSession(sys.argv[2],providers=['CPUExecutionProvider']).run(None,{'image':im.numpy(),'mask':m.numpy()})[0]
    print('same as the original to',abs(o-n(im,m).detach().numpy()).max())
