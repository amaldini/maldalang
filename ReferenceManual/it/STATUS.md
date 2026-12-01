# Italian translation status

English in `ReferenceManual/` is canonical. Each row is the SHA-256 of
the LF-normalized English HTML this Italian page was translated from
(CRLF checkouts must hash the same). After changing an English chapter,
update `it/{file}` and regenerate this table:

```bash
python3 scripts/sync-reference-manual-it-status.py
```

| File | EN SHA-256 |
|------|------------|
| index.html | d6dea5120cde15f08ab39b13b1edbc4a3448b2efcabb9606640cca27d10dbc83 |
| learn.html | 4fe7687d922fce1e8f24763949a9e5793da064b575a0b57e2a7a3dbcfc6857d7 |
| 01-introduction.html | dfd9b88a00111d9c71f76213fc0503f0f2602749b61199d4a16c05a6fec858c5 |
| 02-tools.html | 31ec49010c5e995f7f6468f0d65c8488d898a7a85ee0d204ebc491e506a8c0cc |
| 03-lexical-structure.html | 457a53332fc3958463fd50d37c07ac630b71840df0e9281de5481d32ae9c77c4 |
| 04-data-types.html | 7c34bd1ba04062079999caa739f165eba2e326e0a5e5baa2e7be834b87e2625b |
| 05-variables.html | e89742c2a5f00263b1de9a163bfad9f10936538d5d77e2a92f9fea2269b0c41b |
| 06-arrays.html | 800ebe76942391d85cd26c08dcc19bba899e8f2942e7ea5fff56c527de0fd2fd |
| 07-expressions.html | 9ba151369f132c74ed8f0031e21466e6a668511386c3aa43abb64d5884164581 |
| 08-control-structures.html | 44f3623a29822e46787a80424b4b9ffb12bebcae73021e086ea90900fb7a2868 |
| 09-functions.html | 5e996aaf88a402e1e89e9fccb3257fcc92e4af7cf3dceaeb20a58557bdedd3fa |
| 10-prompts.html | 6d908377ec58d7718b0ecfb00abb1acf0e1d6b8867ee98f2d16cb92fd2aeed76 |
| 11-classes-objects.html | fd24bc5976b67df57f5403894e0d955d55ef35f254e6bd912b3fa1dde9c5c9f3 |
| 12-input-output.html | f71088d6cb3718c6e63234f32c4b0f578f83968e409a94bf18cfe1c3bbeb9743 |
| 13-built-in-functions.html | 725cd646f905648b248aa25765c2ddd50bdcc561a07c5d1b53e2e6e9d1cb33d1 |
| 14-neural-nets.html | 7f63f531029f6ff1e9d4e49f3ba056acc98d1ae8ed24108e81bcc6901e4902c5 |
| 15-graphs.html | 4d257a0345d2a2990c30750867e1d890690b7310b97048c9694a4268b5561ca2 |
| 16-vectordb.html | 7a4ec6c7faa066cf63f83c8a727431893b4f884f99b8335f0881d6b2f58641ba |
| 17-database.html | e5aeb84a439b23f62219283a92ac5de39aa94c8681d084ba0a967da477a89bc7 |
| 18-actors.html | 4aa64f7dcb2e44baa40bcdc49aa99a98230e7e85c6bd521a0a255bbc2f274ae5 |
| 19-agent-orchestration.html | 2ec9d4c3292057d0c45675cebab41c327ae85fef14788a5e490b126fbf0b0bc3 |
| 20-graph-memory.html | 06abcdf2395be9e7b4cb1d17450505a12f881b2b39b5ca4c0f4a85aa9e68b1f8 |
| 21-mcp-server.html | f2da37eb78e150219b0c8726f4ab7c090d2a9b87adae0516fdf5134ccf8d9132 |
| 22-acp.html | 68382b900bbca1addc314f429f7acfc25c5131ad002a3f00e516b0cddd76ba56 |
| 23-durable-workflows.html | 4562f48f7b2e2c983751343d7c3c3449a89067c3478e227b8ef7e878c5cc2398 |
| 24-agentic-runs.html | 4176bd292c9c1aa11ea2ceb7e99440696862e30bd6186710015de1d28bbd3de4 |
| 25-web-ui-hub.html | 2e1bfd1402cbe9816b2f3feb0ba6e2e9a67b366b4376eefe44e6600709da0018 |
| 26-web-ui.html | 1a707250995443f0fff822afd58523a836e9fa104f06e77014cc186ae26f7d81 |
| 27-http-server-html-ui.html | f21db5b1315230037c179f88e848552c507d54ce91533e1525f606ab6282b2a4 |
| 28-browser-javascript-backend.html | a913d5349efd9cdd4ed44d31cb7891493b8a59c8340cc8b6ff58c07087c7e493 |
| 29-rest-api.html | 244c3ec287c19007669c0baaee6a7052b642380911965e1d7f167f0f61c260cc |
| 30-rest-web-client.html | b723acc1ba7e8d80a45d3109eb7dae092ac37d90840b635b88e77b53e08f21ce |
| 31-full-stack-development.html | 6365ea85fddb80138d453a09c9ff0c0d908a837d04103d3ef03a375164630422 |
| 32-dotnet-interop.html | 6b700cc9c84f446eba19ea0c5d55105bbdf7ce232ce6bb97ba2a5662b8e1d964 |
| 33-device-integration.html | 490f64adedd4270aa0b9a32e698a449c9fec9c80efbe43f406f1d16b24e8d3d0 |
| 34-personal-assistant.html | a4fbcb781d3358fd765163e2b50b7266646a5f5e76e9ae0d52b9a44daa5334ac |
| 35-examples.html | 66ab6da23ba1379ee9ce92f73a8db5c3a5df251952b9b2af83d0df9286408864 |
| 36-property-testing.html | ba2d49932fd2952209ee5a6cab346a2df92940bd36d2a3065021404960df48c7 |
| 37-grammar.html | acb3c1f5620341e98251125a969b4e9fc1caed27eb2dd5abaf14f54858fd0499 |
| 38-appendix.html | 09fb6ee0ce973e7a4f54c80408d8b265ef50afec1f2c6574daebb7de80b4408f |
| 39-appendix-gpu-billiards.html | c3c1ba13983cc8a21ba61aa11e672b67bca3bdec5d4c38de4784af2fbbf275aa |
