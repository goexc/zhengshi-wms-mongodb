// Code scaffolded by goctl. Safe to edit.
// goctl 1.10.2

package operating_entity

import (
	"api/pkg/validatorx"
	"github.com/go-playground/validator/v10"
	"net/http"
	"strings"

	"api/internal/logic/operating_entity"
	"api/internal/svc"
	"api/internal/types"
	"github.com/zeromicro/go-zero/rest/httpx"
)

// 经营主体下拉选项
func OptionsHandler(svcCtx *svc.ServiceContext) http.HandlerFunc {
	return func(w http.ResponseWriter, r *http.Request) {
		var req types.OperatingEntityOptionsRequest
		if err := httpx.Parse(r, &req); err != nil {
			httpx.ErrorCtx(r.Context(), w, err)
			return
		}

		// 参数校验
		if err := validatorx.Validator.StructCtx(r.Context(), req); err != nil {
			var es []string
			if errs, ok := err.(validator.ValidationErrors); ok {
				for _, e := range errs {
					es = append(es, e.Translate(validatorx.Trans))
				}
			} else {
				es = append(es, err.Error())
			}
			var resp = types.BaseResponse{
				Code: http.StatusBadRequest,
				Msg:  strings.Join(es, ", "),
			}

			httpx.OkJsonCtx(r.Context(), w, resp)
			return
		}

		l := operating_entity.NewOptionsLogic(r.Context(), svcCtx)
		resp, err := l.Options(&req)
		if err != nil {
			httpx.ErrorCtx(r.Context(), w, err)
		} else {
			httpx.OkJsonCtx(r.Context(), w, resp)
		}
	}
}
