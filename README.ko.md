# Earth 모델 원본

[English](README.md) · **한국어**

이 저장소에서 관리하는 원본은 **모델별 JSON 명세, C# 생성 코드, 지형을 위한 고도 표본**입니다. [탐색 웹](https://kds5601.github.io/earth/)에는 미리보기만 표시합니다. 실제 GLB는 모델을 사용하는 쪽에서 필요한 범위만 생성합니다.

## 모델 찾기

GPT는 GitHub 연결을 통해 `KDS5601/earth-assets`의 [목록](https://raw.githubusercontent.com/KDS5601/earth-assets/main/catalog.json)을 읽고 필요한 항목의 `path`를 조회할 수 있습니다. GitHub 연결 없이도 [OpenAPI 명세](https://raw.githubusercontent.com/KDS5601/earth-assets/main/openapi.json)의 공개 읽기 주소를 사용할 수 있습니다. 코드 실행이 가능한 환경에서는 같은 커밋의 생성기와 자료를 함께 사용합니다.

- [지구 전체](models/earth-wgs84.json) · 전체 개관 정점 2,330,642개와 [상세 지형 288개 구역](examples/world-tile.json) · 전 지구 고도 표본 233,280,000개
- [서울 주변](models/seoul-terrain.json) · 100 × 100 km
- [한라산 주변](models/halla-terrain.json) · 50 × 50 km
- [충칭 스바티 등롱 광장](models/cn-cq-shibati-lantern-court.json) · 약 45 × 45m 외관 시안 · [작도 코드](authoring/shibati/README.md)
- 서울함공원 v2 · [앞갑판](models/kr-seoul-park-foredeck.json), [잠수정](models/kr-seoul-park-dolgorae.json), [조타실](models/kr-seoul-park-wheelhouse.json), [침실](models/kr-seoul-park-berth.json), [통신대](models/kr-seoul-park-radio.json), [기관 제어반](models/kr-seoul-park-gauges.json), [전탐실](models/kr-seoul-park-plotting.json) · 치수가 추정된 독립 장면 7개입니다. 공원 대표 좌표는 검색용입니다.

[웹 미리보기](https://kds5601.github.io/earth/#shibati)는 별도로 배포합니다. 편집용 모델에는 형상과 익명 근거 영역, 절차적 재질이 들어갑니다. 사진은 배포하지 않습니다.

## 함께 만드는 지구 표면

건물이 없는 곳도 좌표로 지형을 조회하고 보정할 수 있습니다. 승인된 보정은 겹치는 지역의 지면에 공유됩니다. 클라이언트 AI가 동영상을 기기에서 해석한 뒤 [건물 형상](examples/video-building.json) 또는 [지형 보정](examples/terrain-correction.json)과 관측 근거를 JSON 한 건으로 [API 1.6](TRANSLATION.ko.md)에 보냅니다. 원본 영상과 프레임은 기여자 기기에 보관합니다.

## 관측 자료 검토와 이력

[관측 제안 예제](examples/observations.json)와 [시점별 조회 규격](TRANSLATION.ko.md#관측-자료와-변경-이력)을 참고합니다. 원본 사진은 기여자가 보관하고 관리자 AI는 공개 가능한 촬영 정보와 형상 차이를 검토합니다.

## AI가 작성한 모델 코드 변환

사용자의 AI가 허가받은 사진을 해석해 모델 명세를 작성합니다. 제작자는 이 JSON을 [v1 변환 규격](TRANSLATION.ko.md)에 따라 검증하고 GLB 또는 OBJ로 변환할 수 있습니다. [로컬 OpenAPI 명세](translate.openapi.json)를 제공합니다. 사진은 보내지 않습니다.

추가 사진이 있으면 [부품별 보정 방법](TRANSLATION.ko.md#사진을-추가하며-같은-부품-고치기)을 따라 기존 부품의 근거를 유지하며 다음 버전을 만듭니다. [수정 예제](examples/refine.json)는 건물 외벽의 상세 메시와 사진 영역을 기록합니다.

## 특정 모델만 생성하기

[로컬 API](TRANSLATION.ko.md#정밀-원본과-웹-미리보기)는 기본으로 4,000 × 2,800 PNG와 같은 크기의 윤곽선을 반환합니다. 이전 크기인 1,280 × 896이 필요하면 `resolution=compact`를 사용합니다. Blender로 편집하려면 [지정한 버전의 GLB를 받거나](TRANSLATION.ko.md#blender로-가져오기) 빌드 후 `dotnet out/Earth.dll build kr-seoul-park-dolgorae`를 실행합니다. 사진 근거와 다음 수정을 위해 모델 JSON도 보관합니다.

.NET 11 SDK에서 저장소 최상위 경로를 기준으로 실행합니다.

```sh
dotnet build src/Earth.csproj -c Release -o out
dotnet out/Earth.dll test
dotnet out/Earth.dll get halla-terrain
dotnet out/Earth.dll build halla-terrain
dotnet out/Earth.dll world-tile 19 4
dotnet out/Earth.dll region 37.49227 127.00524 50
```

마지막 명령은 위도, 경도, 한 변의 길이(km)를 받아 서초동 대법원 주변 50 km 지형을 생성합니다. 건물은 포함하지 않습니다. 결과는 `out/glb/v<모델 버전>/`에 저장되며 사용자 지정 구역은 `custom-region.glb`를 교체합니다. `build` 뒤에 ID를 생략하면 등록된 모델을 전부 생성합니다. `serve`로 `http://127.0.0.1:5192`에서 조회와 변환 API를 실행할 수 있습니다. GitHub Raw는 조회만 지원합니다.

## 다른 AI와 공동 작업하기

허가받은 사진과 실측 자료에서 크기와 구조를 파악해 [명세 규격](model.schema.json)에 맞춰 기록합니다. [건물](examples/building.json)과 [도로](examples/road.json)는 형식 검증용 가상 예제입니다. `dotnet out/Earth.dll validate examples/road.json`으로 확인할 수 있습니다. 기여 요청은 [홈페이지 기여 API](https://kds5601.github.io/earth/guide.html#contribute)로 바로 접수합니다. GitHub 플러그인이 없어도 설치나 로그인을 묻지 않습니다. 자동 사진 복원은 아직 구현하지 않았습니다. 원본 사진과 주거 내부는 올리지 않습니다.

자동 검사와 요청 시 진행하는 관리자 AI 검토 방법은 [기여 검토 절차](REVIEW.ko.md)에 있습니다.

## 단위와 출처

길이는 미터입니다. 지역 모델은 중심 기준 정거리 방위도법을 쓰며 좌표 입력은 동·북·위, GLB는 동·위·남 순서입니다. EGM2008의 해발 0m를 타원체 표면에 맞춘 근사 지형으로 해저도 포함합니다. 법적 판단이나 측량에는 사용할 수 없습니다.

자료는 [NOAA NCEI ETOPO 2022](https://doi.org/10.25921/fd45-gt74)의 [60초 간격 자료](https://oceanwatch.pifsc.noaa.gov/erddap/griddap/ETOPO_2022_v1_60s.html)에서 가공했습니다. [고도 자료 설명](grids/README.md)과 원천 자료의 이용 조건을 확인해 주세요. 자체 코드와 문서에는 Claude 학습을 제한한 [라이선스 영문 원문](LICENSE)을 적용합니다.
