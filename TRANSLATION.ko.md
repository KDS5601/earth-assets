# Earth 모델 코드 변환 규격 v1

[English](TRANSLATION.md) · [변환 API 명세](translate.openapi.json) · [입력 규격](model.schema.json) · [건물 예제](examples/building.json) · [도로 예제](examples/road.json)

사진을 해석하는 일은 각자의 AI가 맡습니다. AI가 작성한 **JSON 모델 코드 한 개**를 제작자의 프로그램이 받아 검증하고, 필요한 3D 형식으로 변환합니다. 이 과정에서 Git에 새 모델을 등록하거나 웹에 공개하지 않습니다.

## AI에 전달할 작성 지침

> 같은 Git 버전의 모델 규격과 예제를 읽고, 허가받은 사진과 치수로 JSON 객체 하나를 작성해 주세요. 대상 위치와 축척을 확인하고, 근거가 부족한 치수는 질문해 주세요. 추정한 값은 source에 밝혀 주세요. 사진 원본, 카메라의 사적 위치, 주거 내부, 비밀 정보, 실행 스크립트, 마크다운 코드 블록은 결과에 넣지 마세요. 범위와 단위를 검증하고 오류가 있으면 pointer가 가리키는 부분을 고쳐 주세요.

기존 대상은 고유 번호를 유지하고 수정할 때 모델의 `version`을 올립니다. 이 값은 API 버전과 별개입니다. `sourceUrl`은 공개할 수 있는 근거 주소이며, 변환기가 이 주소를 열지 않습니다. 검증 성공은 형상 생성이 가능하다는 뜻입니다. 촬영 권한과 정확도, 사생활 보호 여부는 별도로 검토해야 합니다.

## 좌표와 단위

공통 필드는 `id`, `version`, `title`, `kind`, `unit`, `source`, `sourceUrl`, `license`입니다. 영어 제목 `title_en`은 선택 사항입니다. 필드 이름은 대소문자를 구분하고, 사용하지 않는 필드와 null 값은 생략합니다.

| 종류 | 추가 필드 | 해석 |
|---|---|---|
| 지구 `planet` | `segments` | 경도 방향 분할 수는 360, 1080, 2160 중 하나입니다. |
| 지형 `terrain` | `lat`, `lon`, `km` | 기준점 중심의 정사각형입니다. 한 변의 길이만 km 단위입니다. |
| 건물 `building` | `lat`, `lon`, `scope`, `parts` | 외관 또는 허가받은 공용부만 다룹니다. 각 상자는 중심점과 회전 전 전체 크기로 표현합니다. 양의 회전각은 각 상자 중심에서 동쪽을 북쪽으로 돌리는 방향이며 도 단위입니다. |
| 도로 `road` | `lat`, `lon`, `width`, `points` | 전체 폭과 순서가 있는 중심선입니다. 연속한 점의 수평 간격은 1mm 이상으로 두고 급격히 되돌아가는 구간은 나눕니다. |

기준점은 WGS84 위도·경도이며 길이 단위는 미터입니다. 건물과 도로의 원점은 대상의 로컬 기준면에 놓습니다. 좌표는 **동쪽, 북쪽, 위쪽** 순서입니다. 예를 들어 중심이 `[0,0,4]`, 크기가 `[10,12,8]`인 건물은 바닥에서 높이 8m까지 올라옵니다.

검증 결과의 경계 상자와 두 출력 파일은 오른손 좌표계의 Y축을 위로 사용합니다. 지역 모델의 `[동, 북, 위]`는 `[동, 위, -북]`으로, 지구 전체의 지구 중심 좌표 `[X,Y,Z]`는 `[X,Z,-Y]`로 바뀝니다. Blender에서 불러온 뒤에는 월드 좌표를 기준으로 크기를 확인합니다. 지역 표고 기준은 [고도 자료 설명](grids/README.md)을 참고합니다.

## 호출 방법

GitHub Raw는 [공개 조회](openapi.json)만 지원합니다. **변환 요청은 제작자 환경의 로컬 서버에서 처리합니다.** 외부 GPT가 직접 접근하려면 실행 환경에 연결된 도구나 별도 체크아웃이 필요합니다. 웹 탐색 화면은 이 API를 호출하지 않습니다.

저장소 최상위 폴더에서 .NET 11 SDK로 실행합니다.

```sh
dotnet build src/Earth.csproj -c Release -o out
dotnet out/Earth.dll test-api
dotnet out/Earth.dll serve
```

두 번째 터미널에서 같은 [건물 코드](examples/building.json)를 요청 본문에 그대로 보냅니다. Windows에서는 `curl.exe`를 사용합니다.

```sh
curl --fail-with-body -H "Content-Type: application/json" --data-binary "@examples/building.json" http://127.0.0.1:5192/v1/validate
curl --fail -H "Content-Type: application/json" --data-binary "@examples/building.json" "http://127.0.0.1:5192/v1/translate?format=glb" -o building.glb
curl --fail -H "Content-Type: application/json" --data-binary "@examples/building.json" "http://127.0.0.1:5192/v1/translate?format=obj" -o building.obj
```

| POST 경로 | 정상 응답 |
|---|---|
| `/v1/validate` | JSON으로 정점 수, 삼각형 수, 축과 경계 상자를 반환합니다. 예제는 정점 24개, 삼각형 12개, 최솟값 `[-5,0,-6]`, 최댓값 `[5,8,6]`입니다. |
| `/v1/translate?format=glb` | 표면 방향, 정점 색상과 출처 정보를 담은 GLB 파일을 반환합니다. |
| `/v1/translate?format=obj` | 정점과 삼각형 면을 담은 OBJ 파일을 반환합니다. 이용 조건과 기준점 확인을 위해 입력 JSON도 보관합니다. |

요청 본문은 최대 1MiB의 UTF-8 JSON이며 같은 키를 반복할 수 없습니다. 중첩 한도는 32단계입니다. 서버는 한 번에 메시 하나를 생성합니다.

실패하면 `application/problem+json`으로 오류를 반환합니다. 잘못된 JSON이나 출력 형식은 400, 용량 초과는 413, 사진 등 지원하지 않는 형식은 415, 모델 규격이나 도형 오류는 422입니다. AI는 `code`로 원인을 구분하고 `pointer`로 수정할 필드를 찾습니다. 예를 들어 `/parts/0/size`는 첫 번째 상자의 치수입니다. 빈 문자열은 요청 전체를 뜻합니다.

서버 없이 파일로 작업할 수도 있습니다. 변환 명령은 새 파일을 만들며 기존 파일을 덮어쓰지 않습니다.

```sh
dotnet out/Earth.dll validate examples/road.json
dotnet out/Earth.dll translate examples/road.json road.glb
```

공동 모델에 기여할 때만 [기여 절차](AGENTS.md)에 따라 변경 제안을 제출합니다. 자동 승인이나 자동 공개는 없습니다.
