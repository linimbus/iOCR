# RapidOCR models

The source repository keeps the built-in mobile profile and the small profile
files in `models\ocr`. By default, build and release packages copy only the
**mobile** files into the top-level `models\` directory next to the executables;
**small**, **medium** and **server** are distributed as standalone zip packages
(`iOCR-models-small.zip`, `iOCR-models-medium.zip`, `iOCR-models-server.zip`)
and installed on demand from the Settings window.

These ONNX models and character dictionaries are from RapidOCR v3.10.0 and are
downloaded from ModelScope. The built-in OCR engine offers four model profiles
in Settings: **mobile** (PP-OCRv5 mobile, bundled default), **small**
(PP-OCRv6 small), **medium** (PP-OCRv6 medium, high accuracy) and **server**
(PP-OCRv5 server, high accuracy). All profiles use the PP-OCRv4 mobile text-line
orientation classifier.

- `PP-OCRv6_det_small.onnx` (small profile)
  `https://www.modelscope.cn/models/RapidAI/RapidOCR/resolve/v3.10.0/onnx/PP-OCRv6/det/PP-OCRv6_det_small.onnx`
  SHA-256 `090f04abcd9d9a7498bc4ebf677e4cb9bdce1fe4197ddb7e529f1ef44e1ff94f`
- `PP-OCRv6_rec_small.onnx` (small profile)
  `https://www.modelscope.cn/models/RapidAI/RapidOCR/resolve/v3.10.0/onnx/PP-OCRv6/rec/PP-OCRv6_rec_small.onnx`
  SHA-256 `6f327246b50388f3c176ae304bd95767ea6dc0c9ae92153ef8cbe210b3c14884`
- `ppocrv6_dict.txt` (small and medium profiles)
  `https://www.modelscope.cn/models/RapidAI/RapidOCR/resolve/v3.10.0/paddle/PP-OCRv6/rec/PP-OCRv6_rec_small/ppocrv6_dict.txt`
  SHA-256 `b5f2bfe2bdd9448429e3e82b51c789775d9b42f2403d082b00662eb77e401c5d`
- `ch_PP-OCRv5_det_mobile.onnx` (mobile profile)
  `https://www.modelscope.cn/models/RapidAI/RapidOCR/resolve/v3.10.0/onnx/PP-OCRv5/det/ch_PP-OCRv5_det_mobile.onnx`
  SHA-256 `4d97c44a20d30a81aad087d6a396b08f786c4635742afc391f6621f5c6ae78ae`
- `ch_PP-OCRv5_rec_mobile.onnx` (mobile profile)
  `https://www.modelscope.cn/models/RapidAI/RapidOCR/resolve/v3.10.0/onnx/PP-OCRv5/rec/ch_PP-OCRv5_rec_mobile.onnx`
  SHA-256 `5825fc7ebf84ae7a412be049820b4d86d77620f204a041697b0494669b1742c5`
- `ppocrv5_dict.txt` (mobile profile)
  `https://www.modelscope.cn/models/RapidAI/RapidOCR/resolve/v3.10.0/paddle/PP-OCRv5/rec/ch_PP-OCRv5_rec_mobile/ppocrv5_dict.txt`
  SHA-256 `d1979e9f794c464c0d2e0b70a7fe14dd978e9dc644c0e71f14158cdf8342af1b`
- `ch_ppocr_mobile_v2.0_cls_mobile.onnx` (shared text-line orientation classifier)
  `https://www.modelscope.cn/models/RapidAI/RapidOCR/resolve/v3.10.0/onnx/PP-OCRv4/cls/ch_ppocr_mobile_v2.0_cls_mobile.onnx`
  SHA-256 `e47acedf663230f8863ff1ab0e64dd2d82b838fceb5957146dab185a89d6215c`

**medium profile** (downloaded by `model-packages.ps1` when creating the standalone package; not stored in this repository):

- `PP-OCRv6_det_medium.onnx`
  `https://www.modelscope.cn/models/RapidAI/RapidOCR/resolve/v3.10.0/onnx/PP-OCRv6/det/PP-OCRv6_det_medium.onnx`
  SHA-256 `92078b7355007ccfffcd4c8cd441a3afd4538904d06881b29a155e1e679907c2`
- `PP-OCRv6_rec_medium.onnx`
  `https://www.modelscope.cn/models/RapidAI/RapidOCR/resolve/v3.10.0/onnx/PP-OCRv6/rec/PP-OCRv6_rec_medium.onnx`
  SHA-256 `eef444829dbbe18d7fea59a3f6eb75647518d2b3a9568d27c92e42940204894b`
- Shares `ppocrv6_dict.txt` and `ch_ppocr_mobile_v2.0_cls_mobile.onnx` with the small profile.

**server profile** (downloaded by `model-packages.ps1` when creating the standalone package; not stored in this repository):

- `ch_PP-OCRv5_det_server.onnx`
  `https://www.modelscope.cn/models/RapidAI/RapidOCR/resolve/v3.10.0/onnx/PP-OCRv5/det/ch_PP-OCRv5_det_server.onnx`
  SHA-256 `0f8846b1d4bba223a2a2f9d9b44022fbc22cc019051a602b41a7fda9667e4cad`
- `ch_PP-OCRv5_rec_server.onnx`
  `https://www.modelscope.cn/models/RapidAI/RapidOCR/resolve/v3.10.0/onnx/PP-OCRv5/rec/ch_PP-OCRv5_rec_server.onnx`
  SHA-256 `e09385400eaaaef34ceff54aeb7c4f0f1fe014c27fa8b9905d4709b65746562a`
- Shares `ppocrv5_dict.txt` and `ch_ppocr_mobile_v2.0_cls_mobile.onnx` with the mobile profile.

The RapidOCR project is licensed under Apache-2.0:
https://github.com/RapidAI/RapidOCR
