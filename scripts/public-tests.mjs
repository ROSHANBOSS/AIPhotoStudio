import {execFileSync} from 'node:child_process';
import {dirname, join} from 'node:path';
import {fileURLToPath} from 'node:url';
import {copyFileSync, mkdirSync, mkdtempSync} from 'node:fs';
import {checkTypes} from './check-types.mjs';
import {compile,sources} from './build.mjs';
const root=dirname(dirname(fileURLToPath(import.meta.url)));
checkTypes();
for(const name of ['ui_recipes.mjs','ui_editing_english.mjs','road_english.mjs']){
  execFileSync(process.execPath,[join(root,'tests',name)],{cwd:root,stdio:'inherit',windowsHide:true});
}
const build=join(root,'build');
mkdirSync(build,{recursive:true});
const scratch=mkdtempSync(join(build,'public-tests-'));
for(const name of ['Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll']){
  copyFileSync(join(build,'vendor','WebView2',name),join(scratch,name));
}
for(const [file,main] of [['PreviewPngChecks','PreviewPngChecks'],['PersonalExportFaultTests','AIPhotoStudio.Tests.PersonalExportFaultTests']]){
  const exe=join(scratch,file+'.exe');
  compile(exe,main,[...sources('native'),join(root,'tests',file+'.cs')],['/target:exe','/define:PUBLIC_PORTABLE']);
  execFileSync(exe,[join(scratch,'library-check')],{cwd:scratch,stdio:'inherit',windowsHide:true});
}
