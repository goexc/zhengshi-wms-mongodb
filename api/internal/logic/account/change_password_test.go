package account

import (
	"api/internal/svc"
	"api/internal/types"
	"api/pkg/cryptx"
	"context"
	"net/http"
	"testing"
)

func TestChangePasswordRejectsUnauthenticatedAndInvalidUID(t *testing.T) {
	svcCtx := &svc.ServiceContext{}

	resp, err := NewChangePasswordLogic(context.Background(), svcCtx).ChangePassword(&types.ProfilePasswordRequest{
		OldPassword: "old-password",
		Password:    "new-password",
	})
	if err != nil {
		t.Fatalf("unexpected error: %v", err)
	}
	if resp == nil || resp.Code != http.StatusUnauthorized {
		t.Fatalf("expected 401 when uid missing, got %+v", resp)
	}

	badCtx := context.WithValue(context.Background(), "uid", "not-an-object-id")
	resp, err = NewChangePasswordLogic(badCtx, svcCtx).ChangePassword(&types.ProfilePasswordRequest{
		OldPassword: "old-password",
		Password:    "new-password",
	})
	if err != nil {
		t.Fatalf("unexpected error: %v", err)
	}
	if resp == nil || resp.Code != http.StatusBadRequest {
		t.Fatalf("expected 400 when uid invalid, got %+v", resp)
	}

	postResp, err := NewChangePasswordPostLogic(context.Background(), svcCtx).ChangePasswordPost(&types.ProfilePasswordRequest{
		OldPassword: "old-password",
		Password:    "new-password",
	})
	if err != nil {
		t.Fatalf("unexpected error: %v", err)
	}
	if postResp == nil || postResp.Code != http.StatusUnauthorized {
		t.Fatalf("expected POST delegate to return 401 when uid missing, got %+v", postResp)
	}
}

func TestPasswordMatchVerificationForAccountChange(t *testing.T) {
	salt := "unit-test-salt"
	stored := cryptx.PasswordEncrypt(salt, "secret123")
	if !cryptx.PasswordMatch(salt, "secret123", stored) {
		t.Fatal("expected matching old password to verify")
	}
	if cryptx.PasswordMatch(salt, "wrong123", stored) {
		t.Fatal("expected mismatched old password to fail")
	}
}
