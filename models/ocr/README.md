# RapidOCR models

The source repository keeps these files in `models\ocr`; build and release
packages copy them directly into the top-level `models\` directory next to the
executables.

These ONNX models and character dictionaries are from RapidOCR v3.10.0 and are
downloaded from ModelScope. The built-in OCR engine offers two model profiles
in Settings: **small** (default, PaddleOCR PP-OCRv6 small) and **mobile**
(PP-OCRv5 mobile). Both profiles use the PP-OCRv4 mobile text-line orientation
classifier.

- `PP-OCRv6_det_small.onnx` (small profile)
  `https://www.modelscope.cn/models/RapidAI/RapidOCR/resolve/v3.10.0/onnx/PP-OCRv6/det/PP-OCRv6_det_small.onnx`
  SHA-256 `090f04abcd9d9a7498bc4ebf677e4cb9bdce1fe4197ddb7e529f1ef44e1ff94f`
- `PP-OCRv6_rec_small.onnx` (small profile)
  `https://www.modelscope.cn/models/RapidAI/RapidOCR/resolve/v3.10.0/onnx/PP-OCRv6/rec/PP-OCRv6_rec_small.onnx`
  SHA-256 `6f327246b50388f3c176ae304bd95767ea6dc0c9ae92153ef8cbe210b3c14884`
- `ppocrv6_dict.txt` (small profile)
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

The RapidOCR project is licensed under Apache-2.0:
https://github.com/RapidAI/RapidOCR
