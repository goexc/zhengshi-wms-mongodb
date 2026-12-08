package jwtx

import (
	"fmt"
	"github.com/golang-jwt/jwt/v4"
)

func GetToken(secretKey, uid, name, deviceType string, iat, seconds int64) (string, error) {
	return GetTokenWithVersion(secretKey, uid, name, deviceType, iat, seconds, 0)
}

func GetTokenWithVersion(secretKey, uid, name, deviceType string, iat, seconds, tokenVersion int64) (string, error) {
	claims := make(jwt.MapClaims)
	claims["exp"] = iat + seconds
	claims["iat"] = iat
	claims["uid"] = uid
	claims["name"] = name
	claims["device_type"] = deviceType
	if tokenVersion > 0 {
		claims["tv"] = tokenVersion
	}
	token := jwt.New(jwt.SigningMethodHS256)
	token.Claims = claims
	return token.SignedString([]byte(secretKey))
}

func TokenKey(accessToken string) string {
	return fmt.Sprintf("%s", accessToken)
}
