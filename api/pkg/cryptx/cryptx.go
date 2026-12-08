package cryptx

import (
	"crypto/subtle"
	"fmt"

	"golang.org/x/crypto/scrypt"
)

func PasswordEncrypt(salt, password string) string {
	dk, _ := scrypt.Key([]byte(password), []byte(salt), 32768, 8, 1, 32)
	return fmt.Sprintf("%x", string(dk))
}

// PasswordMatch compares the derived password hash against storedHash in constant time.
func PasswordMatch(salt, password, storedHash string) bool {
	computed := PasswordEncrypt(salt, password)
	return subtle.ConstantTimeCompare([]byte(computed), []byte(storedHash)) == 1
}
