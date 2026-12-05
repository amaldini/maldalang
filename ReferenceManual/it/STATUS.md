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
| index.html | 1a7744f338d90241a792b50bc4de583cc88c549babdc51aad76ac93b7e5ad311 |
| learn.html | 2265c131b7d76a239b2a880b8f0e22ca6f5769dd03adc5122ad054069f49f195 |
| 01-introduction.html | 6c08f853104b45c14538f11482e288a17135b4bf3eb08890c6dc3d242d75345f |
| 02-tools.html | 841a0cdc2cdc6dd63c672569a5b7e8bdbcc1b8ddae6ffec5c088b5423bcb79fe |
| 03-lexical-structure.html | 82afe124c6f42b3f13070facb42ba6f85ade499891d12ebefb3e6b4be48eebe5 |
| 04-data-types.html | 593b7a3538fb41aa58518b0b2d96f3de0989812396ef81ddb434f4498b9201a9 |
| 05-variables.html | d6b3e1943cf3f81b59abcd3b5700ba790393642fef436c1ac376887660c70d58 |
| 06-arrays.html | 644b9e65ee5524da49a0a9de6f5b488085609d8241a3b93f1a6d01281af5c577 |
| 07-expressions.html | 055dd42115df080b78db92851c44abeef748942fd30570a433b4a93170e3e403 |
| 08-control-structures.html | 82f813cad83acee8fac96b3236bb2dfd8733af949d2ed04aaf06804031fe93d9 |
| 09-functions.html | a6cf656a756128532edc51f4ede54aebfb7d9deacf1b15e434c82faed47454cc |
| 10-prompts.html | eb3e87e2d8b66ddda2d04252dbac47b74b347bcd5df58cbb27fa7586bc7a09cb |
| 11-classes-objects.html | 7ab80beaefcb1d02ee4a6f76df2cbe254a8b23111f23f4d030a599a5aac2a50d |
| 12-input-output.html | 94d2d5bbd72335e599d8271b30a69e75d5f18f605f6d6d9521bc802d82ca2be4 |
| 13-built-in-functions.html | 621c5f261c6d3de674c4b4df5784b4380d68805174b9fec231a02b38726a6a9d |
| 14-neural-nets.html | 18d73df5682235c1fbcba71b2593891b879ea6556bf54f28b0ea40c63be60496 |
| 15-graphs.html | 8d8474fb0e5275f05551d0f3cc17b075e8fc02758b526d710a384904f519589f |
| 16-vectordb.html | bbe3adc573b52b4c8946dc195edc5c8565bb8a5fd47f55eebb172627b67316f0 |
| 17-database.html | d624b9351e2f606097d8f56ee0090ebbd3be05964b29006bbc751832f7f91afa |
| 18-actors.html | 62a0aa4d1e0ee9c907385396f78e607ddaac2a80e0b6c71d3809d65a4e263a84 |
| 19-agent-orchestration.html | 16559c8912841aed395784450d226f61cb9d89fe2fe92391b8fe435da3ad3a99 |
| 20-graph-memory.html | f69857c60ffa5a37840dcc1f152b001fd45f5e4d45d9e33824a18db57313caaf |
| 21-mcp-server.html | a62235ba690bdf6b5e36a92375cb4fa73b6ca15563dc846a6809959d0c03454a |
| 22-acp.html | a4432755680f041e01f533c84e82a9f2f4d88e1b8456a6540110e7ac66829290 |
| 23-durable-workflows.html | 418f7d33e40f505441e0302f3875f3b81212cf976a060a7d7b4493bd59f49edc |
| 24-agentic-runs.html | 3effd3e632a0007cc67ab3e1e5da5a7408c3f7834a6a80338755ad9da66ae7b2 |
| 25-web-ui-hub.html | b2af5946ef10b63822d51c4c6cea8841a834d6018d80a0178258361d2074c3c9 |
| 26-web-ui.html | 7cf9c63ed2de17691c002d22c3a7ff7bd7bf12f3990ac609a9ba64d04b2ad451 |
| 27-http-server-html-ui.html | 44d2d73c1e2faecf5b34183133343ad4c7080ca61737ce049ff579612585522c |
| 28-browser-javascript-backend.html | e5cda5d9c096a853f15696a214faeebd10b38522e284636be74746ecc9c19d72 |
| 29-rest-api.html | c8a6878092d7a21e0c2ef5c9b2d7371f4527204af52f72d1f3ee63310b72cf2d |
| 30-rest-web-client.html | 59f5fda14ff080b5ea5a3f0608c681edc4c78884680376a6ef5b177b21c1f872 |
| 31-full-stack-development.html | 53d1cd3c9c803144bc54da4cf6ea60cfef83a81d1a5d6d13dd7f978ecfe34979 |
| 32-dotnet-interop.html | f724c0a340f3299a71a98b7b0431cfae5998bc59b63e2dbdfd739d248c568367 |
| 33-device-integration.html | 6c9c181f25a28694bfed2d9ed6c873d064118bb96cdaba90584fef02ae3135f2 |
| 34-personal-assistant.html | 4379c39393797a619c1e6eff7128e1b1545333edcde729ec114f6a49c2547ee3 |
| 35-examples.html | b35037292a080554124f2b79f46961cdf5e887579eecf306f1d20f51f8ed60b0 |
| 36-property-testing.html | 3f190f678e4e6ebf02160837c182741fe23d60ec09d354a1aed0972126a6a421 |
| 37-grammar.html | ba6c920b9e85ba437de874389469b67cec1b4343a9f58d103bf3184885f2beef |
| 38-appendix.html | beae67ea256ec559bfdd3af9a5d24ef0606ba0ae8b9d9c9a2107e75d55bd839e |
| 39-appendix-gpu-billiards.html | a683863b26cbbe6215a5ca167d28c73cfb8020d84e4871b845044f5411a06c26 |
