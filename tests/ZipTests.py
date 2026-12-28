"""Round-trip and interoperability checks against the built Windows application."""
import os,struct,sys,subprocess,tempfile,zipfile,random,shutil
from pathlib import Path

project = Path(__file__).resolve().parents[1]
app = Path(sys.argv[1]).resolve() if len(sys.argv)>1 else project/'FileHelm.exe'
if not app.is_file():
    sys.exit('Build FileHelm.exe first with Zostav.ps1')
framework = Path(os.environ['WINDIR'])/'Microsoft.NET'
compiler = next(framework.glob('Framework*/v4.0.30319/csc.exe'))
failures=[]
def check(ok, label):
    print(('PASS' if ok else 'FAIL'),label)
    if not ok: failures.append(label)
def run(mode,*args,ok=True):
    done=subprocess.run([driver,app,mode,*args],capture_output=True,timeout=60)
    if ok and done.returncode: print(done.stderr.decode('cp852','replace')[:750])
    return done.returncode==0
def tree(path):
    return {f.relative_to(path).as_posix():None if f.is_dir() else f.read_bytes() for f in path.rglob('*')}
def pack(name,*items,ok=True):
    return run('pack',dest,name,*items,ok=ok)
def unzip(file,ok=True):
    return run('unpack',dest,file,ok=ok)
def rejected(path,label):
    before=tree(dest)
    result=unzip(path,ok=False)
    check(not result and tree(dest)==before,label)
with tempfile.TemporaryDirectory(dir=project,prefix="ArchTest-") as tmp:
    base=Path(tmp)
    driver=base/'ZipDriver.exe'
    subprocess.run([compiler,'/nologo','/target:exe','/out:'+str(driver),
                    '/win32manifest:'+str(project/'FileHelm.manifest'),
                    project/'tests'/'ZipDriver.cs'],check=True)
    src=base/'zdroje';src.mkdir()
    dest=base/'výstup';dest.mkdir()
    sub=src/'Priečinok ěšč 🚀'
    (sub/'empty').mkdir(parents=True)
    (sub/'podpriečinok').mkdir()
    (sub/'podpriečinok'/'0.txt').touch()
    (sub/'ľúbim.txt').write_bytes('test Žilina\n'.encode()*50000)
    (src/'bez prípony').write_bytes(b'ABCD')
    (src/'random.bin').write_bytes(random.Random(247).randbytes(1024*1024))
    expected=tree(src)
    archive=dest/'Prvý archív.zip'
    check(pack(archive.name,*src.iterdir()),'multiple files, Unicode, nested and empty folders')
    with zipfile.ZipFile(archive) as z:
        check(z.testzip() is None and {i.filename.rstrip('/'):None if i.is_dir() else z.read(i) for i in z.infolist()}==expected,'independent ZIP reader, CRC and exact content')
        check(z.getinfo(sub.name+'/ľúbim.txt').compress_size<10000,'compressible data reduced')
    check(unzip(archive) and tree(dest/archive.stem)==expected,'round trip byte comparison')
    check(unzip(archive) and tree(dest/(archive.stem+' (2)'))==expected,'numbered extraction, existing content preserved')
    old=archive.read_bytes()
    check(not pack(archive.name,sub,ok=False) and archive.read_bytes()==old,'no overwrite of existing ZIP')
    check(tree(src)==expected,'original files unchanged')
    check(not pack('same.zip',sub,sub,ok=False),'duplicate source names')
    for mode in [zipfile.ZIP_STORED,zipfile.ZIP_DEFLATED]:
        path=base/('foreign'+str(mode)+'.ZIP')
        with zipfile.ZipFile(path,'w',mode) as z:
            z.writestr('folder/test.bin',b'abcdefg'*20000)
            z.writestr('cesta\\špeciálne.txt',b'ABCD')
        check(unzip(path) and (dest/path.stem/'folder/test.bin').read_bytes()==b'abcdefg'*20000 and (dest/path.stem/'cesta/špeciálne.txt').read_bytes()==b'ABCD','external ZIP method '+str(mode))
    long=base/'long.zip'
    with zipfile.ZipFile(long,'w') as z:z.writestr('longdir/'*35+'a.txt','abc')
    check(unzip(long) and (dest/long.stem/('longdir/'*35+'a.txt')).read_bytes()==b'abc','paths over 260 characters')
    bad=base/'broken.zip';bad.write_bytes(old[:-100])
    rejected(bad,'truncated archive rejected')
    for method in [zipfile.ZIP_STORED,zipfile.ZIP_DEFLATED]:
        path=base/('damaged'+str(method)+'.zip')
        with zipfile.ZipFile(path,'w',method) as z:
            z.writestr('first.txt','valid')
            z.writestr('second.bin',random.Random(1).randbytes(60000))
            off=z.getinfo('second.bin').header_offset
        data=bytearray(path.read_bytes());data[off+1024]^=1;path.write_bytes(data)
        with zipfile.ZipFile(path) as z: assert z.testzip()=='second.bin'
        rejected(path,'damaged data rejected, method '+str(method))
    for filename,entries in [('collision',[('foo',b'a'),('FOO',b'b')]),('badpath',[('ok',b'a'),('../invalid',b'b')]),('folderdata',[('data/',b'not empty')])]:
        path=base/(filename+'.zip')
        with zipfile.ZipFile(path,'w') as z:
            for entry,data in entries:z.writestr(entry,data)
        rejected(path,filename+' rejected, no partial output')
    dot=base/'relative.zip'
    with zipfile.ZipFile(dot,'w') as z:
        z.writestr('./',b'')
        z.writestr('./folder/file','example')
    check(unzip(dot,ok=False) and (dest/'relative/folder/file').read_text()=='example','relative ./folder/file')
    small=base/'small.zip'
    with zipfile.ZipFile(small,'w') as z:
        with z.open('one','w',force_zip64=True) as f:f.write(b'123456789')
    check(unzip(small) and (dest/'small/one').read_bytes()==b'123456789','ZIP64 local header')
    for kind,offset in [('smaller',-1),('larger',1)]:
        data=bytearray(small.read_bytes())
        struct.pack_into('<I',data,data.index(b'PK\x01\x02')+24,9+offset)
        path=base/(kind+'.zip');path.write_bytes(data)
        rejected(path,'wrong declared size '+kind)
    test=base/'test.dat';test.write_bytes(b'abcd'*4194304)
    check(pack('single.zip',test) and unzip(dest/'single.zip') and (dest/'single/test.dat').read_bytes()==test.read_bytes(),'single file 16 MiB')
    check(abs(test.stat().st_mtime-(dest/'single/test.dat').stat().st_mtime)<2.1,'timestamp kept within ZIP resolution')
    check(pack('empty.zip',sub/'empty') and unzip(dest/'empty.zip') and (dest/'empty/empty').is_dir(),'empty folder on its own')
    badname=base/'prefix .zip';shutil.copyfile(small,badname)
    check(unzip(badname) and (dest/'prefix/one').exists(),'space before ZIP extension')
    check(not pack('missing.zip',test,base/'missing',ok=False) and not (dest/'missing.zip').exists(),'missing source rolls back compression')
    check(not run('pack',sub,'recursive.zip',sub,ok=False) and tree(src)==expected,'archive inside source blocked')
    check(not list(dest.glob('.filehelm-*.tmp')),'temporary data cleaned up')
if failures: print('Failures:',failures)
sys.exit(bool(failures))
