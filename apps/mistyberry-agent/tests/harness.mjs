// The socket fixture supplies only API responses. Git, Node, Python and bubblewrap are real.
import assert from "node:assert/strict";
import { readFileSync, rmSync, writeFileSync } from "node:fs";

export async function verifyHarness({
  work, rejectWork, call, post, waitApproval, tree, cwd, git, chats, models, runs, directPath,
}) {
  const assistant = {engine:"custom", apiMode:"assistant", model:"model"};
  const create = (initialPrompt, mode) => post("/sessions", {
    ...assistant, initialPrompt, workspaceTools:true, mode,
  });
  const result = async (id) => {
    await call("/sessions/"+id+"/stream");
    return await call("/sessions/"+id);
  };
  assert.deepEqual(models.modes, ["plan","accept-edits","sandbox"]);
  assert.equal(models.assistantPolicy.version, "mistyberry-code-v2");
  const original = readFileSync(cwd+"/demo.md","utf8");
  for (const action of ["reject","stale","interrupt"]) {
    const {id} = await create("review "+action, "accept-edits");
    const approval = await waitApproval(id,"workspace-edit");
    const patch = await work("previewEdit",id,approval);
    assert.equal(patch.before, original);
    if (action === "interrupt") {
      await call("/sessions/"+id+"/interrupt",{});
    } else if (action === "reject") {
      await work("approveAction",id,approval,false);
    } else {
      writeFileSync(cwd+"/demo.md","other author");
      await work("approveAction",id,approval,true,null,patch.revision);
    }
    const {session} = await result(id);
    assert.equal(session.status, {reject:"completed", stale:"failed", interrupt:"interrupted"}[action]);
    assert.equal(session.pendingApproval, null);
    assert.equal(readFileSync(cwd+"/demo.md","utf8"), action === "stale" ? "other author" : original);
    writeFileSync(cwd+"/demo.md",original);
  }
  const first = chats.length;
  const loop = await create("exhaust tools","plan");
  assert.equal((await result(loop.id)).session.status,"failed");
  assert.equal(chats.length-first,6);
  assert.ok(chats.slice(first).every(req => req.maxTokens===4096));
  for (const choice of ["cancel","changed","private","exit","share"]) {
    const python = choice !== "share";
    const file = cwd+(python?"/verify.py":"/verify.cjs");
    writeFileSync(file,python ? [
      "from pathlib import Path",
      "import os, socket",
      "assert not Path('/work/demo.md').exists()",
      "assert not Path('/home/hope').exists()",
      "assert 'MISTYBERRY_APP_INSTANCE_TOKEN' not in os.environ",
      "assert not socket.if_nameindex() or len(socket.if_nameindex()) == 1",
      "try:",
      "    Path('/work/shadow').touch()",
      "    assert False",
      "except OSError: pass",
      "print('output-for-review')",
    ].join("\n") : 'console.log("output-for-review")');
    const {id} = await create(python?"test python":"test node","sandbox");
    const requested = await waitApproval(id,"workspace-run");
    const task = await work("previewTask",id,requested);
    assert.equal(task.files.length,1);
    assert.equal(task.bytes,readFileSync(file).length);
    assert.equal(task.output,null);
    await rejectWork(409,"approveAction",id,requested,true,null,null,{revision:task.revision,shareOutput:true});
    if (choice==="changed") writeFileSync(file,"raise Exception('edited after review')");
    await work("approveAction",id,requested,choice!=="cancel",null,null,{revision:task.revision,shareOutput:false});
    if (!["changed","cancel"].includes(choice)) {
      const output = await waitApproval(id,"workspace-output");
      const preview = await work("previewTask",id,output);
      assert.equal(preview.exitCode,0,preview.output);
      assert.match(preview.output,/output-for-review/);
      assert.notEqual(task.revision,preview.revision);
      await rejectWork(409,"approveAction",id,output,true,null,null,{revision:task.revision,shareOutput:true});
      await work("approveAction",id,output,choice!=="private",null,null,{revision:preview.revision,shareOutput:choice==="share"});
    }
    const finished = await result(id);
    assert.equal(finished.session.status,choice==="changed"?"failed":"completed");
    assert.doesNotMatch(JSON.stringify(finished),/output-for-review/);
    const reply = chats.at(-1).messages.at(-1).content;
    if (choice==="share") assert.match(reply,/output-for-review/);
    else assert.doesNotMatch(reply,/output-for-review/);
    if (choice==="exit") assert.equal(reply,"Exit code: 0");
    if (choice==="private") assert.equal(reply,"Test result withheld");
    rmSync(file);
  }

  const init = { action:"save", objective:"continue", criterion:"tests pass", maxTurns:2, minutes:5, revision:0 };
  const goal = (id, command={action:"snapshot"}) => work("sessionGoal",id,command);
  await rejectWork(409,"sessionGoal",directPath.split("/").at(-1),init);
  const personal = (await post("/sessions",assistant)).id;
  await rejectWork(400,"sessionGoal",personal,{...init,maxTurns:9});
  assert.equal((await goal(personal,init)).status,"ready");
  await rejectWork(409,"sessionGoal",personal,{action:"clear",revision:0});
  await call("/workbench/sessionGoal",{args:[personal,{action:"snapshot"}]},404,"2");
  const schedule = {action:"schedule",revision:1,expectedSequence:0,delaySeconds:60};
  await rejectWork(400,"sessionGoal",personal,{...schedule,offline:true});
  assert.equal((await goal(personal,schedule)).status,"scheduled");
  await rejectWork(409,"advanceGoal",personal,"early",2,0,true);
  assert.equal((await goal(personal,{action:"pause",revision:2})).status,"paused");
  const request = [personal,"dedup",3,0,false];
  const before = chats.length;
  await Promise.all([work("advanceGoal",...request),work("advanceGoal",...request)]);
  await result(personal);
  assert.equal(chats.length,before+1);
  assert.equal(chats.at(-1).tools ?? null,null);
  const next = await goal(personal);
  assert.equal(next.status,"next");
  assert.equal(next.usedTurns,1);
  assert.ok(next.deadline);
  await rejectWork(409,"advanceGoal",personal,"bad",next.revision,0,true);
  await work("advanceGoal",personal,"second",next.revision,next.latestSequence,true);
  await result(personal);
  const exhausted = await goal(personal);
  assert.equal(exhausted.status,"limit");
  assert.equal(exhausted.deadline,next.deadline);
  await rejectWork(409,"advanceGoal",personal,"extra",exhausted.revision,exhausted.latestSequence,false);
  const tasks = await work("taskCenter",{scope:"goals",custom:true,goals:true});
  assert.equal(tasks.items.find(row => row.sessionId===personal).goal.status,"limit");
  assert.equal((await work("taskCenter",{scope:"goals",custom:false,goals:true})).total,0);

  const one = await post("/sessions",assistant);
  const two = await post("/sessions",{workspaceId:tree.id,engine:"codex",model:"model"});
  assert.equal(two.projectId,one.projectId);
  assert.equal(tree.existsOnDisk,true);
  await goal(one.id,init);
  await goal(two.id,init);
  const team = (action="snapshot",revision,options={}) => work("projectTeam","w",{action,revision,custom:true,...options});
  const members = [one,two].map(({id,workspaceId,engine}) => ({sessionId:id,workspaceId,engine}));
  members[1].after=one.id;
  const roster = {members,maxTurns:2};
  await rejectWork(409,"projectTeam","w",{...roster,action:"save",revision:0,custom:true,members:[...members].reverse()});
  const saved = await team("save",0,roster);
  assert.equal(saved.revision,1);
  assert.equal((await team("snapshot",0,{custom:false})).unavailable,true);
  await rejectWork(409,"advanceGoal",one.id,"solo",1,0,false);
  await rejectWork(409,"advanceGoal",two.id,"dependency",1,0,false,1);
  await team("pause",1);
  await rejectWork(409,"advanceGoal",one.id,"paused",1,0,true,2);
  await team("resume",2);
  const collision = [cwd,tree.worktreePath].map(path=>path+"/same.txt");
  for (const path of collision) writeFileSync(path,"collision");
  await rejectWork(409,"advanceGoal",one.id,"conflict",1,0,true,3);
  for (const path of collision) rmSync(path);
  await work("advanceGoal",one.id,"first",1,0,true,3);
  await result(one.id);
  assert.equal((await team()).usedTurns,1);
  await rejectWork(409,"advanceGoal",two.id,"dependency",1,0,false,4);
  assert.equal((await goal(one.id,{action:"finish",revision:2})).status,"complete");
  await work("advanceGoal",two.id,"second",1,0,true,4);
  await result(two.id);
  const last = await goal(two.id);
  assert.equal(last.status,"review");
  assert.equal((await team()).usedTurns,2);
  await rejectWork(409,"advanceGoal",two.id,"extra",last.revision,last.latestSequence,false,5);
  await goal(two.id,{action:"finish",revision:last.revision});
  const pair={revision:5,custom:true,sourceWorkspaceId:tree.id,targetWorkspaceId:"w"};
  const preview = () => work("mergeTeam","w",{...pair,action:"preview"});
  assert.equal((await preview()).outcome,"current");
  const commit = (path,filename) => {
    writeFileSync(path+"/"+filename,"approved\n");
    git("-C",path,"add",filename);
    git("-C",path,"commit","-qm","验证合并审批");
  };
  commit(tree.worktreePath,"member.md");
  const ff = await preview();
  assert.equal(ff.outcome,"fast-forward");
  assert.deepEqual(ff.paths,["member.md"]);
  commit(cwd,"main.md");
  await rejectWork(409,"mergeTeam","w",{...pair,action:"merge",ticket:ff.ticket});
  const merge = await preview();
  assert.equal(merge.outcome,"merge");
  const grant={...pair,action:"merge",ticket:merge.ticket};
  const applied = await work("mergeTeam","w",grant);
  assert.equal(applied.outcome,"merged");
  assert.equal(applied.revision,6);
  assert.equal(applied.commit,git("rev-parse","HEAD").toString().trim());
  await rejectWork(409,"mergeTeam","w",grant);
  assert.equal((await team("clear",6)).members.length,0);
  await Promise.all(runs);
  console.log("Harness passed: patches, budgets, offline Python and Node, output consent, goals, team dependencies, conflict guards and reviewed Git merge");
}
