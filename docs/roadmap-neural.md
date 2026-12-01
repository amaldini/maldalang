# MALDA neural-nets kit

**Status:** N0–N4 and N6–N21 landed; N5 partial  
**Created:** 2026-09-20  
**Audience:** maintainers extending `math.*`, `nn.*`, and the offline AI_Theory track after Final 1.0

This is the plan that makes MALDA a **good place to explore neural nets** —
Karpathy / from-scratch pedagogy, not PyTorch. Prefer
[`Examples/AI_Theory/`](../Examples/AI_Theory/README.md),
[Reference Manual 14](../ReferenceManual/14-neural-nets.html#signatures) (the idea of a net is [14.1](../ReferenceManual/14-neural-nets.html#what-a-net-is); linear algebra stays in [chapter 13](../ReferenceManual/13-built-in-functions.html#math)),
and the out-of-scope list below for engines that stay out of core.

**Bar today:** `math.dot` / `matmul` / `transpose`, the `nn.*` namespace
(activations, local derivatives, `dense` / `denseBackward`, `mseGrad`,
`softmaxGrad`), the student track through XOR / softmax / attention /
microgpt, JS decision-boundary playgrounds (`malda play`), hash-embedding
2D projection + VectorDB neighbors, and host-only `new OnnxModel(path)`
inspect + forward. `math.sigmoid` / `tanh` / `softmax` remain and call
the same functions as `nn.sigmoid` / `tanh` / `softmax`. `nn.relu`, `nn.mse`, and
`nn.crossEntropyFromLogits` are only on `nn`.

**Not in scope:** a `tensor` language type, an autograd tape, an `Adam`
builtin / DataLoader, GPU training, a general ONNX trainer, product apps or vertical
packs (`AGENTS.md`). Serious inference runtimes stay an **optional pack out
of tree** (`MaldaLang.Compiler/OptionalPack/`). `nn.dense` is one layer
with an explicit activation derivative. `Dense` / `Sequential` stack those
layers and can apply online SGD. `Parallel` adds or concatenates branches
that share an input. They are not a module zoo and not a tape.

---

## Guiding principles

1. **Teach the idea, do not hide it.** Named chain-rule gradients stay in
   `xor_neural_net.malda`. `nn.denseBackward` multiplies by the local
   activation derivative and returns `dInput` / `dWeights` / `dBias`; it
   does not build a tape.
2. **Linear algebra stays on `math.*`.** Activations, local derivatives, and
   one dense layer live on `nn.*`. Do not add `tensor.*` or flat aliases
   (`AGENTS.md`). `math.sigmoid` / `tanh` / `softmax` remain. `relu`, `mse`, and
   `crossEntropyFromLogits` are only on `nn`.
3. **Functions beat keywords.** No new parser syntax for layers or tapes
   ([`docs/roadmap-language-constructs.md`](roadmap-language-constructs.md)).
4. **Three backends for `math.*` linear algebra and `nn.*`.** Interpreter,
   C# transpile, and JavaScript all run that slice. VectorDB / LlamaEmbedder
   / `OnnxModel` stay host-only
   ([`docs/spec/backend-capability-matrix.md`](spec/backend-capability-matrix.md)).
5. **Offline examples remain the bar.** AI_Theory programs seed RNG and need
   no API key. Pretrained GGUF / cross-encoder files are optional extras.

---

## Themes and priority

| Rank | Workstream | Status | Why |
|------|------------|--------|-----|
| 0 | **N0** Roadmap file | Landed | One place to track this work (this document) |
| 1 | **N1** `math.*` primitives | Landed | XOR / attention reimplemented matmul and sigmoid |
| 2 | **N2** Track gaps | Landed | Student path jumped from chain rule to a 2-4-1 MLP |
| 3 | **N3** Decision-boundary playground | Landed | Print-only nets hide geometry |
| 4 | **N4** Inspect small models | Landed | Consume-to-learn: embeddings + restricted ONNX |
| 5 | **N5** Didactic data | Partial | Inline arrays; `identity.onnx`; `mnist_digits.malda` (5×5 glyphs); `next_char.malda` (repeated word). No MNIST download, no ImageNet |
| 6 | **N6** Docs / Web IDE | Landed | Chapter 13 + start-here + catalog |
| 7 | **N7** `nn.*` namespace | Landed | Activations, local derivatives, dense forward/backward |
| 8 | **N8** Curriculum programs | Landed | Grad check, init scale, holdout, momentum, RNN, conv, residual/dropout. No new builtins |
| 9 | **N9** Bridge into attention | Landed | Embedding row, bigram, layer norm, one attention head. No new builtins |
| 10 | **N10** Bridge into the transformer | Landed | Context MLP, sinusoids, gradient clip, Adam moments, one decoder block. No new builtins |
| 11 | **N11** `Dense` / `Sequential` | Landed | Host classes plus `nn.sequential`. Fixed dense stack, online SGD. No tape, no Adam |
| 12 | **N12** Local layers | Landed | `Conv`, `Embedding`, `Rnn`, `LayerNorm`, `Attention`. Same `forward` / `backward` / `sgd` contract. No tape |
| 13 | **N13** Spatial layers | Landed | `Conv2D`, pooling, `Flatten`, `BatchNorm2D`, `Dropout2D`, `Activation`. `Sequential` stacks any of them. No tape, no Adam |
| 14 | **N14** Parallel composition | Landed | `Parallel` (`add` / `concat`) and `Identity`. Same `forward` / `backward` / `sgd` contract. No tape, no gate |
| 15 | **N15** Save and load weights | Landed | `state()` / `load(state)` on every layer. Train once, reload into a net built the same way. No architecture in the state, no file format of its own |
| 16 | **N16** `INeuralLayer`, `train()`/`eval()`, custom layers | Landed | One C# layer dispatch. `train()`/`eval()` walk `Sequential` and `Parallel`. A user class with `forward` / `backward` is a layer |
| 17 | **N17** Batched pipeline & `fit` polish | Landed | End-to-end mini-batching (`NCHW -> Flatten -> Dense`), 2D `nn.mse`, and optional deterministic shuffle / batching on `Sequential.fit` |
| 18 | **N18** Expose gradients (`grads()`) | Landed | `grads()` mirrors `state()`. User-written Momentum, Adam, weight decay, and gradient clipping read that tree. No optimizer builtin |
| 19 | **N19** Layer ergonomics | Landed | Generic N-D `Dropout(p)`, projected `SelfAttention(dim, scale?)` for variable-length sequences, and clearer init/documentation |
| 20 | **N20** Runtime performance & SIMD | Landed | Flat `double[]` spatial storage, cached conv weights, direct dropout RNG and activation kernels, `i,k,j` SIMD `dot`/`matmul`/`dense`, `Float64Array` in JS, and a C# transpile path that skips `RuntimeValue` wrapping |
| 21 | **N21** `OnnxModel` hardening | Landed | Rectangular feeds of any rank, `int32` / `int64` / `double` / `bool` tensors that follow the input type, and an idempotent `close()` |

```text
N0  roadmap file                          (landed)
N1  math.dot / matmul / transpose         (landed)
    math.sigmoid / tanh / softmax
N2  perceptron + softmax_classifier       (landed)
N3  xor_decision_boundary (malda play)    (landed)
    softmax_decision_boundary (malda play)
N4  embedding_2d + OnnxModel              (landed)
N5  tiny fixtures, not a DataLoader       (partial)
    mnist_digits.malda (5x5, not a download)
N6  RM / start-here / catalog             (landed)
N7  nn.relu / leakyRelu / elu / gelu / silu / softplus
    nn.dRelu / dSigmoid / …               (landed)
    nn.dense / denseBackward
    nn.mseGrad / softmaxGrad
N8  gradcheck_dense / init_scale          (landed)
    glyph_holdout / momentum_valley
    rnn_delay / conv_stroke / conv_classifier
    residual_dropout
N9  embed_row / next_char                 (landed)
    layer_norm / attention_step
N10 next_char_mlp / positional_encoding   (landed)
    grad_clip / adam_valley
    sentence_decoder
N11 Dense / Sequential / nn.sequential   (landed)
    online SGD on a fixed dense stack
N13 Conv2D / pools / Flatten / BatchNorm2D
    Dropout2D / Activation                (landed)
    Sequential stacks those layers
N14 Parallel add / concat + Identity      (landed)
N15 state() / load(state) on every layer  (landed)
    save_load_state.malda
N16 INeuralLayer + container train/eval   (landed)
    user-defined layers in Sequential / Parallel
N17 NCHW -> Flatten -> Dense batching     (landed)
    2D nn.mse + Sequential.fit shuffle/batch
N18 layer.grads() mirroring state()       (landed)
    adam_grads.malda — user-land Adam + clip
N19 N-D Dropout + projected SelfAttention (landed)
N20 flat buffers, zero-alloc RNG, SIMD    (landed)
N21 OnnxModel N-D tensors, int32, close() (landed)
```

---

## N1 — `math.*` linear algebra

| Call | Role |
|------|------|
| `math.dot(a, b)` | 1D vectors, same length, scalar |
| `math.matmul(a, b)` | 2D@2D, 2D@1D, or 1D@2D |
| `math.transpose(matrix)` | 2D nested array |
| `math.sigmoid(x)` / `tanh` | Scalar or elementwise 1D/2D. Also on `nn` |
| `math.softmax(array, temperature?)` | Probability normalization. Also on `nn` |

`nn.relu`, `nn.mse`, and `nn.crossEntropyFromLogits` are only on `nn`.
`math.zeros` / `randn` already existed.
Do not add Glorot init or `oneHot` unless a later slice needs them.

---

## N2 — Student track

After `chain_rule.malda`:

1. `perceptron.malda` — one neuron; AND/OR vs XOR failure
2. `xor_neural_net.malda` — 2-4-1 MLP, named backprop
3. `softmax_classifier.malda` — 3-class 2D softmax

SVM / attention / microgpt stay. Do not mix tabular RL (`sarsa_cliff`) into
the net files. A neural policy gradient stays a net file
(`reinforce_bandit.malda`).

---

## N3 — See the net

`Examples/Games/xor_decision_boundary.malda` — `malda play`. Canvas grid
colored by the XOR MLP, four training points overlaid. No new `ui.chart`.

---

## N4 — Inspect, do not train

- `Examples/AI_Theory/embedding_2d.malda` — `embedHash` + two projection
  axes + VectorDB neighbors (offline; LlamaEmbedder optional later).
- `new OnnxModel(path)` — `inputs()` / `outputs()` / `run(feeds)`. Host-only.
  C# transpile auto-includes `Microsoft.ML.OnnxRuntime` when the source
  mentions `OnnxModel` (same idea as `LlamaEmbedder` → LLamaSharp).
  Example: `Examples/AI_Theory/onnx_inspect.malda` on
  `Examples/AI_Theory/data/identity.onnx`, then the optional
  `malda memory download-rerank` cross-encoder.

---

## Out of scope (keep out of core)

- Language `tensor` / autograd tape / an Adam builtin / DataLoader
- A module zoo beyond `Dense` / `Sequential` / `Parallel` / `Identity`, the local layers `Conv`, `Embedding`, `Rnn`, `LayerNorm`, `Attention`, `SelfAttention`, `Dropout`, and the spatial layers in N13 (`Conv2D`, `MaxPool2D`, `AvgPool2D`, `Flatten`, `BatchNorm2D`, `Dropout2D`, `GlobalAvgPool2D`, `GlobalMaxPool2D`, `Activation`)
- GPU, distributed training, ONNX training loops
- Downloading MNIST / ImageNet in the OSS repo (`mnist_digits.malda` is ten 5×5 glyphs on the chapter 14 step)
- A second plotting namespace

---

## N7 — `nn.*`

`math.dot` / `matmul` / `transpose` stay the linear-algebra primitives.
`nn` groups the neural-net helpers. `math.sigmoid` / `tanh` / `softmax` remain
and call the same functions. `relu`, `mse`, and `crossEntropyFromLogits` are only on `nn`.

| Call | Role |
|------|------|
| `nn.relu` / `sigmoid` / `tanh` / `leakyRelu` / `elu` / `gelu` / `silu` / `softplus` | Scalar or elementwise 1D/2D. `relu` is only on `nn`. `leakyRelu` alpha defaults to `0.01`; `elu` alpha defaults to `1` |
| `nn.mse(pred, target)` | Mean squared error. Only on `nn` |
| `nn.crossEntropyFromLogits(logits, targetIndex)` | Classification loss from logits and a class index. Only on `nn` |
| `nn.dRelu` / `dLeakyRelu` / `dElu` / `dGelu` / `dSilu` / `dSoftplus` / `dSigmoid` / `dTanh` | Derivative with respect to the pre-activation |
| `nn.dense(x, weights, bias?, activation?)` | `{ pre, out }`. Weights are `[in, out]` |
| `nn.denseBackward(x, weights, upstream, activation?, pre?)` | `{ dInput, dWeights, dBias }`. Pass forward `pre` when the activation is not linear |
| `nn.mseGrad(pred, target)` | Elementwise `pred - target` (gradient of `1/2 (p-t)^2`) |
| `nn.softmaxGrad(logits, target)` | `softmax(logits)` minus a class index or a same-length vector |

`Examples/AI_Theory/xor_neural_net.malda` keeps the named chain rule.
`Examples/AI_Theory/nn_dense.malda` trains the same XOR net through `nn.dense`.

---

## N11 — `Dense` / `Sequential`

A fixed stack of dense layers. `forward` / `backward` call `nn.dense` / `nn.denseBackward`. `fit` is online SGD and returns the mean loss of the last epoch. `loss` is `"mse"` or `"crossEntropy"`. There is no tape and no Adam. Interpreter, C# transpile, and JavaScript all run it.

| Call | Role |
|------|------|
| `new Dense(in, out, activation?, scale?)` | One layer. Default scale is `1/sqrt(in)`. Same RNG as `math.seed` |
| `new Sequential([layer, ...])` | Stack of layers with `forward` and `backward`. `sgd` skips a layer that has none. `nn.sequential` still builds `Dense` from specs |
| `nn.sequential([[in, out, activation?, scale?], ...])` | Same stack from layer specs |
| `forward` / `backward` / `sgd` | Vector in. `sgd(lr)` applies the gradients stored by `backward` |
| `Sequential.fit(inputs, targets, epochs, lr, loss?)` | One sample at a time. Default loss is `mse` |

`Examples/AI_Theory/sequential_xor.malda` is the 2-4-1 XOR net. `xor_neural_net.malda` and `nn_dense.malda` stay handwritten.

---

## N8 — Curriculum programs

No new `nn.*` names. Each file stays offline and prints an `ok` line. Files that draw weights call `math.seed`. Local helpers stay in the file that teaches them. The chain starts at `mnist_digits.malda`, then the one-step policy gradient, then the checks below. `cartpole_neural.malda` stays a shaped score of the pole and the cart. `grand_prix_neural.malda` fits the same dense layer to a coach on simplified Grand Prix centerlines (`malda play`). Showcase autoplay in `maldanoid.malda` fits a 4-12-1 net to a wall-bounce intercept coach and blends the paddle over as the loss falls. `spoken_reward.malda` fits a 4-12-1 net (x, y, x², y²) to a reward you paint or name in a sentence; the creature follows the net, so a new sentence leaves it walking the old hill until the field catches up.

| File | Idea |
|------|------|
| `reinforce_bandit.malda` | `nn.softmaxGrad` of the sampled action, scaled by `reward − baseline`, on a 1-4-2 net |
| `gradcheck_dense.malda` | Central difference vs `nn.denseBackward` on one ReLU layer |
| `init_scale.malda` | Uniform saturates a deep sigmoid stack; Xavier does not. He keeps ReLU activations smaller than the same uniform draw |
| `glyph_holdout.malda` | Train the ten 5×5 glyphs; two flipped pixels swap 8 with 9, so holdout is not perfect |
| `momentum_valley.malda` | Same learning-rate step, with a velocity, on a steep quadratic |
| `rnn_delay.malda` | Sigmoid recurrence shrinks a gradient; a tanh Elman net recalls a bit from three steps ago |
| `conv_stroke.malda` | One 3×3 kernel slid across 5×5 dashes. The backward pass adds into those nine weights |
| `conv_classifier.malda` | Same dashes through `new Conv(3)` and a sigmoid `Dense`. The map is flattened; `Dense.backward` is reshaped into `Conv.backward` |
| `residual_dropout.malda` | A skip beats a deep sigmoid stack on `y = x`; a Bernoulli mask zeros a unit only on the train forward |

`malda play Examples/Games/softmax_decision_boundary.malda` draws the three softmax regions. N5 stays partial: still no MNIST download.

---

## N9 — Bridge into attention

No new `nn.*` names. Each file stays offline, calls `math.seed`, and prints an `ok` line. The chain continues `residual_dropout.malda` and stops at `attention_step.malda`. N10 continues from there to `attention_is_all_you_need.malda`. Embeddings, layer norm, and the one attention head stay handwritten.

| File | Idea |
|------|------|
| `embed_row.malda` | One step writes the gradient into the selected embedding row and leaves the other rows put |
| `next_char.malda` | Bigram on a repeated inline word. `nn.crossEntropyFromLogits` plus the same row scatter |
| `layer_norm.malda` | A deep product grows; mean and standard deviation keep it near 1. Central difference on the scale |
| `attention_step.malda` | One head, `QK^T / sqrt(d)`, trained onto a marked token. A causal mask blocks position 0 from reading position 2 |

---

## N10 — Bridge into the transformer

No new `nn.*` names. Adam and the gradient clip stay programs: you still own the moments and the cap. Each file stays offline and prints an `ok` line. The chain inserts `next_char_mlp.malda` after `next_char.malda`, `grad_clip.malda` and `adam_valley.malda` after `momentum_valley.malda`, and `positional_encoding.malda` plus `sentence_decoder.malda` after `attention_step.malda`, before `attention_is_all_you_need.malda`.

| File | Idea |
|------|------|
| `next_char_mlp.malda` | Both samples end on `a`. A hidden layer on the two embedding rows names `b` after `x` and `c` after `y` |
| `grad_clip.malda` | The same learning rate explodes on a steep quadratic; a length cap walks toward zero |
| `adam_valley.malda` | Bias-corrected `m` and `v` on the momentum valley. SGD stays far |
| `positional_encoding.malda` | Fixed `sin` / `cos` positions. Position 0 is `0, 1`. Position 1 matches `sin(1)` and `cos(1)` |
| `sentence_decoder.malda` | One causal block overfits `abca` → `bcab`. The dense gradient is clipped before the step |

---

## N13 — Spatial layers

Host classes, same contract as `Dense`: `forward` remembers the input, `backward` stores gradients, `sgd` subtracts them. No tape and no Adam. Interpreter, C# transpile, and JavaScript all run them. `new Sequential` accepts these layers and a nested `Sequential`. `nn.sequential` still builds a `Dense` stack. `Sequential.fit` still expects a vector output.

Tensors are CHW when `input[0][0][0]` is a number, and NCHW when that slot is a row. A batch of one stays NCHW. `Conv2D` padding `"same"` uses `ceil(input / stride)` on each axis. Pool `backward` takes only the upstream. `Dropout2D` drops elements of a CHW or NCHW map; `eval()`, and `p` of `0`, leave the map unchanged. `Activation` is elementwise on a vector or a nested tensor so a conv block inside `Sequential` can be nonlinear.

| Call | Role |
|------|------|
| `new Conv2D(inChannels, outChannels, kernelSize, stride?, padding?, scale?)` | Weights `[in, out, k, k]` and a bias. Default scale `1/sqrt(in * k * k)`. Padding `"valid"` or `"same"` |
| `new MaxPool2D(poolSize, stride?)` / `AvgPool2D` | Downsample. Default stride is the pool size |
| `new Flatten()` | Nested numeric tensor to one vector, and back |
| `new GlobalAvgPool2D()` / `GlobalMaxPool2D()` | One number per channel |
| `new BatchNorm2D(numFeatures, momentum?, eps?)` | Per-channel norm. `train()` / `eval()`. `backward` needs a training forward |
| `new Dropout2D(p)` | Element dropout on CHW/NCHW. No `sgd` |
| `new Activation(name)` | Elementwise. Names match `Dense`. No parameters |

`Examples/AI_Theory/cnn_basic_layers.malda` walks one CHW map. `cnn_composable.malda` trains two conv blocks plus a classifier. `conv_classifier.malda` stays the one-channel `Conv`. The reference manual covers composition in [14.10.1](../ReferenceManual/14-neural-nets.html#compose) and convolution in [14.11.6](../ReferenceManual/14-neural-nets.html#conv2d) and [14.11.7](../ReferenceManual/14-neural-nets.html#conv-net).

---

## N14 — Parallel composition

`new Parallel([branch, ...], merge)` gives the same input to every branch. `merge` is `"add"` or `"concat"`. `add` requires the same shape and sends the same upstream to every branch, then sums the input gradients. `concat` joins vectors, or joins CHW / NCHW maps on the channel axis, and `backward` splits that axis before the same sum. `new Identity()` returns the input. A residual block is `new Parallel([block, new Identity()], "add")`. A `Parallel` is a layer, so an outer `Sequential` can hold it. No tape, no Adam, and no learned gate.

`Examples/AI_Theory/parallel_compose.malda` checks the sum, the skip, the joined vector, and one channel stack. `residual_dropout.malda` keeps the handwritten skip. The reference manual section is [14.10.2](../ReferenceManual/14-neural-nets.html#parallel).

---

## N15 — Save and load weights

Every layer class has `state()` and `load(state)`. Interpreter, C# transpile, and JavaScript all run them; the C# side is one helper (`MaldaLang/BuiltIns/NeuralState.cs`) and the JS side is one table beside the layer constructors in `malda-js-runtime.js`.

`state()` returns a plain object: `type` (the class name), a deep copy of each parameter array under its property name, and `layers` (`Sequential`) or `branches` (`Parallel`) with the state of each child. A layer without parameters gives only `type`. `BatchNorm2D` saves `runningMean` / `runningVar` beside `gamma` / `beta`, so an `eval()` forward after `load` matches.

`load(state)` copies numbers into the live arrays. It does not construct layers: the program builds the same net, then loads. It walks the whole state once to check types, child counts, array lengths, and finite numbers, and only then writes, so a refused state leaves the net unchanged. Hyperparameters (activation, stride, padding, dropout `p`, the `train` / `eval` mode) stay with the constructor.

There is no file format. `toJSON(net.state())` plus `io.writeFile` saves; `net.load(parseJSON(io.readFile(path)))` restores. A `malda play` game can embed that JSON text in its source.

| Call | Role |
|------|------|
| `layer.state()` | `{ type, <parameters>..., layers? / branches? }`. Copies, not views |
| `layer.load(state)` | Same types and shapes as `state()` on this net. Checks everything before it writes. Returns `null` |

`Examples/AI_Theory/save_load_state.malda` trains XOR, loads the JSON text into a net drawn from another seed, and shows a refused state. The reference manual section is [14.10.3](../ReferenceManual/14-neural-nets.html#state).

---

## N16 — `INeuralLayer`, recursive `train()`/`eval()`, and custom layers

Host layers share one internal `INeuralLayer` (`MaldaLang/BuiltIns/INeuralLayer.cs`). `NeuralState` reads the type name, the parameter names, and the child key from it. The interpreter and the C# transpile dispatcher call `NeuralLayerDispatch` instead of a branch per layer class.

`Sequential` and `Parallel` have `train()` and `eval()` on the interpreter, the C# transpile, and JavaScript. Each call walks the children and invokes the same method when the child has it: `BatchNorm2D`, `Dropout2D`, a nested container, or a class that defines the method. A child without it is left alone. `Examples/AI_Theory/cnn_composable.malda` calls `cnn.eval()` before the inference pass.

A MALDA class with `forward` and `backward` can sit in `Sequential` or `Parallel`. `sgd`, `train`, and `eval` are optional. JavaScript already called those methods when they existed. The C# containers do the same: the interpreter runs the method, and a transpiled class is kept as the live object and called from the container. `state()` still describes the built-in layers. A user layer in the tree has no parameter record, and `state()` says so.

The reference manual sections are [14.10](../ReferenceManual/14-neural-nets.html#sequential) and [14.10.2](../ReferenceManual/14-neural-nets.html#parallel). Completions list `train` and `eval` on both containers.

---

## N17 — Batched pipeline (`NCHW -> Flatten -> Dense`), 2D `nn.mse`, and `Sequential.fit`

`Dense.forward` and `backward` take a vector or a `[batch, inFeatures]` matrix on the interpreter, the C# transpile, and JavaScript. The matrix path is `nn.dense` / `nn.denseBackward`. A batch bias gradient is the sum over the rows.

`Flatten` still turns a CHW map, and any tensor of rank 3 or less, into one vector. An NCHW batch (`input[0][0][0]` is a row) becomes `[batch, channels * height * width]`, and `backward` restores that shape. `BatchNorm2D` already normalized across `N > 1`; the rows now reach `Dense`.

`nn.mse` accepts two matrices of the same shape and returns the mean over every cell, beside the scalar and vector cases. `nn.mseGrad` was already elementwise on a matrix.

`Sequential.fit(inputs, targets, epochs, lr, loss?, batchSize?, shuffle?)` keeps the old call. `batchSize` defaults to `1`: one sample, then `sgd`, before the next sample. A larger size stacks that many samples (vectors become a matrix, CHW maps become NCHW) for one forward, one backward, and one `sgd`. The last batch of an epoch may be shorter. `shuffle` defaults to `false`. `true` reorders each epoch with `math.randomInt`, so `math.seed` fixes the order on that backend. `Examples/AI_Theory/batch_fit.malda` is one batch step and one NCHW score. The reference manual sections are [14.6](../ReferenceManual/14-neural-nets.html#losses), [14.10](../ReferenceManual/14-neural-nets.html#sequential), and [14.11.7](../ReferenceManual/14-neural-nets.html#conv-net).

---

## N18 — Expose gradients (`grads()`) for user-land optimizers

Momentum, Adam, weight decay, and gradient clipping stay out of the builtins. `grads()` makes them practical on a `Sequential` or `Parallel`.

`layer.grads()` runs on the interpreter, the C# transpile, and JavaScript. It returns the same kind of object as `state()`: `type`, a deep copy of each gradient from the last `backward`, and `layers` or `branches` for a container. The names are the learned parameters. `BatchNorm2D` still saves `runningMean` and `runningVar` in `state()`; they are buffers, so `grads()` omits them. An `Embedding` `table` is zeros except the row selected by the last `forward`. A layer with no parameters returns `{ type }` even before `backward`. A layer that has parameters throws `requires backward() first` until `backward` has stored a gradient. A user class in the tree has no gradient record, and `grads()` says so, the same way `state()` does.

Changing the copy does not change the gradient `sgd` applies. The program owns the optimizer: clip or add `decay * weight` on the copy, write the new numbers into a `state()` object, and `load` it. `Examples/AI_Theory/adam_grads.malda` is one clipped Adam step. The reference manual section is [14.10.4](../ReferenceManual/14-neural-nets.html#grads).

---

## N19 — Layer ergonomics

`new Dropout(p)` drops elements of a numeric tensor: a vector, a matrix, CHW, NCHW, or a deeper nest. The walk is storage order. `p` is in `[0, 1)`. Training keeps each element with probability `1 - p` and multiplies it by `1 / (1 - p)`. `eval()`, and `p` of `0`, copy the tensor and draw no random numbers. `math.seed` fixes which elements drop on that backend. `backward` multiplies by the same factors. There is no `sgd`. `Dropout2D` stays the layer that reads only CHW and NCHW. A `Sequential` of `Dense` and `Dropout` is an MLP with dropout, and `train()` / `eval()` on the container reach it.

`new SelfAttention(dim, scale?)` owns `wq`, `wk`, and `wv`, each `[dim, dim]`. `Attention(length, dim, scale?)` is unchanged. `forward(x, mask?)` reads `[sequence, dim]`, so the same weights accept another length. Scores are `scale · QK^T`, then a row softmax, then times `V`. The score scale defaults to `1/sqrt(dim)`. The three matrices are still drawn with width `1/sqrt(dim)`; `scale` does not change that draw. A mask entry below `0.5` blocks that score and its gradient. There is no bias. `grads()` copies the three gradients from the last `backward`.

Seeded defaults are unchanged. A bias, when the layer has one, is drawn from the same interval as the weights. The activation name does not scale the draw. It bends the sum after the bias is added. Pass `0` for zeros.

| Call | Role |
|------|------|
| `new Dropout(p)` | Element dropout on any numeric tensor. No `sgd` |
| `new SelfAttention(dim, scale?)` | `wq`, `wk`, `wv` are `[dim, dim]`. Sequence length is the row count of `forward` |

`Examples/AI_Theory/self_attention.malda` is one MLP step through `Dropout` and one head on two lengths, with a causal mask. The reference manual sections are [14.10.5](../ReferenceManual/14-neural-nets.html#init), [14.11.8](../ReferenceManual/14-neural-nets.html#dropout), and [14.11.9](../ReferenceManual/14-neural-nets.html#self-attention).

---

## N20 — Runtime performance & SIMD

The numbers and the seeded draws stay the same. Each output cell of a product still adds along the inner index from 0, so a vectorized `i, k, j` loop matches the old scalar loop.

Spatial maps (`Conv2D`, pooling, `BatchNorm2D`, `Dropout2D`, the global pools) keep their values in one `Flat4<T>` / `Flat2<T>` array instead of a rank-4 CLR array. `Conv2D` keeps a flat copy of the kernel and the `RuntimeValue` leaves that produced it. A later `forward` reuses that copy while every leaf is the same object. `sgd` writes the new cells into the copy. A program that replaces a weight, or `load()`, changes a leaf, and the next pass reads the tree again.

`Dropout` and `Dropout2D` draw each mask element with `NextUnitRandom()`, one `NextDouble` and no argument list. That is `randomFloat(0, 1)`. `Rnn` and `Activation` call `NnStdLib.MapActivation` on the `double[]` they already hold.

`math.dot`, `math.matmul`, and `nn.dense` / `denseBackward` multiply with `Vector<double>` and then add in inner-index order. JavaScript packs the same products into a `Float64Array` and adds in that order. A transpiled `math.dot`, `math.matmul`, `nn.dense`, `nn.denseBackward`, `nn.relu`, `nn.sigmoid`, or `nn.tanh` calls `NeuralFast` on the values the expression already produced, and returns a `double`, a `List<object>`, or a dictionary.

---

## N21 — `OnnxModel` hardening

`run(feeds)` reads a rectangular nest of any rank and returns that same rank. A sequence is `[N, T, D]`. A vision map is `[N, C, H, W]`. A ragged nest fails before the session runs.

The tensor sent to the model follows the input element type. `float` stays `float`. `double` stays `double`, so a value that `float` would round survives. `int32` is `DenseTensor<int>`. `int64` is `DenseTensor<long>`. A boolean input takes `true` and `false` and the output is booleans. Any other element type fails with that type's name.

`close()` disposes the native `InferenceSession`. A second `close()` does nothing. After the first, `inputs()`, `outputs()`, and `run()` fail. `modelPath` stays readable. Chapter 14.12 and `NeuralCompletionCatalog` name `close`.

---

## Related

- Games kit (JS canvas): [`docs/roadmap-games.md`](roadmap-games.md)
- Built-in checklist: [`AGENTS.md`](../AGENTS.md)
- Backend matrix: [`docs/spec/backend-capability-matrix.md`](spec/backend-capability-matrix.md)
