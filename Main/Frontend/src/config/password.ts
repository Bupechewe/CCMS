import { z } from 'zod'
import './validation'

/** The same rule the API applies. */
export const PASSWORD_MIN_LENGTH = 8

export const PASSWORD_HINT = `Use at least ${PASSWORD_MIN_LENGTH} characters, including uppercase and lowercase letters, a number, and a special character.`

export const passwordSchema = z
  .string()
  .min(PASSWORD_MIN_LENGTH, `Use at least ${PASSWORD_MIN_LENGTH} characters.`)
  .max(128, 'Use no more than 128 characters.')
  .regex(/[A-Z]/, 'Include an uppercase letter.')
  .regex(/[a-z]/, 'Include a lowercase letter.')
  .regex(/[0-9]/, 'Include a number.')
  .regex(/[^a-zA-Z0-9]/, 'Include a special character.')

/** Six digits, however they were typed or pasted. */
export const emailCodeSchema = z
  .string()
  .transform((value) => value.replace(/[\s-]/g, ''))
  .pipe(z.string().regex(/^\d{6}$/, 'Enter the 6-digit code from the email.'))
