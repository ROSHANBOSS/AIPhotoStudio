import fs from 'node:fs';
import path from 'node:path';
import {build, root, run, version} from './build.mjs';

const output=path.resolve(process.argv[2] || path.join(root,'build'));
const app=path.join(output,'portable');
const filename='AIPhotoStudio-'+version+'-windows-x64-portable.zip';
const archive=path.join(output,filename);
if(fs.existsSync(app)||fs.existsSync(archive))
  throw Error('Portable output already exists. Choose another output folder.');
run(process.execPath,[path.join(root,'scripts','bootstrap.mjs')]);
fs.mkdirSync(output,{recursive:true});
const staging=fs.mkdtempSync(path.join(output,'.aiphoto-package-'));
try{
  const candidate=build('portable',path.join(staging,'portable'));
  const zip=path.join(staging,filename);
  run(process.env.AIPHOTO_BUILD_PYTHON||'python',['-B',path.join(root,'scripts','write-portable.py'),candidate,zip,version]);
  fs.renameSync(candidate,app);
  try{fs.renameSync(zip,archive);}
  catch(error){fs.renameSync(app,candidate);throw error;}
  console.log(archive);
}finally{
  fs.rmSync(staging,{recursive:true,force:true});
}
