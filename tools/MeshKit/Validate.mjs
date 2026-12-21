// QA only. Run on Atlas.Tests model fixtures under artifacts/Advanced/captures/<run>.
import { readFile, readdir } from "node:fs/promises";
import { join, resolve, basename } from "node:path";
import { pathToFileURL } from "node:url";
import { createRequire } from "node:module";
import assert from "node:assert/strict";
const run = process.argv[2];
assert.match(run, /^[\w-]+$/);
const work = resolve("artifacts/Advanced");
const qa = join(work, "GltfCheck", "node_modules");
const require = createRequire(join(work, "GltfCheck", "package.json"));
const validator = require("gltf-validator");
const { NodeIO } = await import(pathToFileURL(join(qa,"@gltf-transform/core/dist/index.js")));
const { ALL_EXTENSIONS } = await import(pathToFileURL(join(qa,"@gltf-transform/extensions/dist/index.js")));
const { MeshoptDecoder } = await import(pathToFileURL(join(qa,"meshoptimizer/index.js")));
await MeshoptDecoder.ready;
const io = new NodeIO().registerExtensions(ALL_EXTENSIONS).registerDependencies({"meshopt.decoder":MeshoptDecoder});
let failures=0, checked=0;
const root = join(work,"captures",run,"models");
for(const group of await readdir(root)){
    const folder=join(root,group);
    const atlas=JSON.parse(await readFile(join(folder,"atlas-geometry.json"),"utf8"));
    for(const level of atlas.levels){
        if(!/^(Model|LOD[0-7])\.gl(tf|b)$/.test(level.name))continue;
        const path=join(folder,level.name);
        const report=await validator.validateBytes(new Uint8Array(await readFile(path)),{
            uri:level.name, externalResourceFunction:async uri=>{
                assert.equal(uri,basename(uri));
                assert.match(uri,/^(Model|LOD[0-7])\.bin$/);
                return new Uint8Array(await readFile(join(folder,uri)));
            }
        });
        const document=await io.read(path);
        const primitives=document.getRoot().listMeshes().flatMap(m=>m.listPrimitives());
        let triangles=0,vertices=0;
        for(const p of primitives){
            const pos=p.getAttribute("POSITION"), index=p.getIndices();
            assert.ok(pos && index);
            assert.ok(pos.getArray().every(Number.isFinite));
            assert.ok(index.getArray().every(i=>i<pos.getCount()));
            triangles+=index.getCount()/3;
            vertices+=pos.getCount();
        }
        assert.equal(vertices,level.vertices);
        assert.equal(triangles,level.triangles);
        assert.equal(primitives.length,level.parts);
        const { numErrors, numWarnings, messages }=report.issues;
        console.log(JSON.stringify({file:group+"/"+level.name,vertices,triangles,numErrors,numWarnings,
            issues:messages.slice(0,8).map(i=>i.code)}));
        if(numErrors>0){
            console.log(messages.filter(i=>i.severity===0).slice(0,4));
            failures++;
        }
        checked++;
    }
}
assert.ok(checked>=8);
assert.equal(failures,0);
